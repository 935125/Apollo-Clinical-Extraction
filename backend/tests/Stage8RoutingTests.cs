using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Models;
namespace Apollo.Backend.Tests;
public sealed class Stage8Clock : TimeProvider {
 private DateTimeOffset now=DateTimeOffset.UtcNow;
 public override DateTimeOffset GetUtcNow()=>now;
 public void Advance(TimeSpan value)=>now+=value;
}
public class Stage8RoutingTests {
 [Theory]
 [InlineData(408)] [InlineData(429)] [InlineData(500)] [InlineData(503)]
 public async Task TransientFailuresAreBoundedAndNeverPersistSuccess(int status) {
  using var f=new FoundryFactory { MaxRetries=2 }; f.Azure.Status=(HttpStatusCode)status;
  using var c=f.CreateClient(); using var r=await FoundryWorkflowTests.Submit(c,false);
  Assert.Equal(HttpStatusCode.ServiceUnavailable,r.StatusCode); Assert.Equal(3,f.Azure.Calls);
  Assert.Equal(0,f.Repository.Saves); Assert.Empty(await f.Repository.ListExtractionsAsync());
 }
 [Theory] [InlineData("malformed")] [InlineData("bad-schema")] [InlineData("truncated")] [InlineData("cross-drug")]
 public async Task InvalidOutputNeverBecomesSuccessfulExtraction(string mode) {
  using var f=new FoundryFactory(); f.Azure.Mode=mode; using var c=f.CreateClient();
  using var r=await FoundryWorkflowTests.Submit(c,false);
  Assert.Equal(HttpStatusCode.UnprocessableEntity,r.StatusCode); Assert.Equal(0,f.Repository.Saves);
 }
 [Theory] [InlineData("LocalOnnx")] [InlineData("Unknown")]
 public void RemovedProvidersPreventStartupBeforeAnyInference(string provider) {
  using var f=new FoundryFactory {PrimaryProvider=provider};
  var error=Record.Exception(()=>f.CreateClient());
  // MVC's deferred host may surface disposal while unwinding the rejected host startup.
  Assert.True(error is Microsoft.Extensions.Options.OptionsValidationException or ObjectDisposedException, error?.ToString());
  Assert.Equal("EXTRACTION_PROVIDER_INVALID",ProviderDiagnostics.Error(new ExtractionOptions {Provider=provider},new FoundryOptions()));
  Assert.Equal(0,f.Azure.Calls);Assert.Equal(0,f.Repository.Saves);
 }
 [Fact] public async Task TransientRetrySuccessPreservesCorrelation() {
  using var f=new FoundryFactory {MaxRetries=2}; f.Azure.StatusSequence.Enqueue(HttpStatusCode.ServiceUnavailable);f.Azure.StatusSequence.Enqueue(HttpStatusCode.OK);
  using var c=f.CreateClient();c.DefaultRequestHeaders.Add("X-Correlation-ID","audit-synthetic-retry");
  using var r=await FoundryWorkflowTests.Submit(c,false);r.EnsureSuccessStatusCode();
  var result=(await r.Content.ReadFromJsonAsync<ClinicalExtractionResponse>())!;
  Assert.Equal(2,f.Azure.Calls);Assert.Equal(1,f.Repository.Saves);Assert.All(f.Azure.CorrelationIds,id=>Assert.Equal(result.CorrelationId,id));
  Assert.Equal(2,result.ModelMetadata.Attempts![0].HttpAttempts);
 }
 [Fact] public async Task RetryAfterBeyondBudgetDoesNotRetryEarly() {
  using var f=new FoundryFactory {MaxRetries=4,TimeoutSeconds=.1};f.Azure.Status=HttpStatusCode.TooManyRequests;f.Azure.RetryAfterSeconds=60;
  using var c=f.CreateClient();using var r=await FoundryWorkflowTests.Submit(c,false);
  Assert.Equal(HttpStatusCode.ServiceUnavailable,r.StatusCode);Assert.Contains("AZURE_RATE_LIMITED",await r.Content.ReadAsStringAsync());Assert.Equal(1,f.Azure.Calls);
 }
 [Fact] public async Task CircuitBreakerOpensAndRecoversWithOneProbe() {
  var clock=new Stage8Clock();using var f=new FoundryFactory {CircuitThreshold=2,Clock=clock};f.Azure.Status=HttpStatusCode.ServiceUnavailable;
  using var c=f.CreateClient();for(int i=0;i<2;i++){using var failed=await FoundryWorkflowTests.Submit(c,false);Assert.Equal(HttpStatusCode.ServiceUnavailable,failed.StatusCode);}
  using var opened=await FoundryWorkflowTests.Submit(c,false);Assert.Contains("AZURE_CIRCUIT_OPEN",await opened.Content.ReadAsStringAsync());Assert.Equal(2,f.Azure.Calls);
  clock.Advance(TimeSpan.FromSeconds(31));f.Azure.Status=HttpStatusCode.OK;using var recovered=await FoundryWorkflowTests.Submit(c,false);recovered.EnsureSuccessStatusCode();Assert.Equal(3,f.Azure.Calls);
 }
 [Fact] public async Task AmbiguousTransportFailureIsNotAutomaticallyReposted() {
  using var f=new FoundryFactory {MaxRetries=4};f.Azure.Mode="network";using var c=f.CreateClient();using var r=await FoundryWorkflowTests.Submit(c,false);
  Assert.Equal(HttpStatusCode.ServiceUnavailable,r.StatusCode);Assert.Equal(1,f.Azure.Calls);Assert.Equal(0,f.Repository.Saves);
 }
 [Fact] public async Task TimeoutFailsAndCallerCancellationDoesNotPersist() {
  using var f=new FoundryFactory {TimeoutSeconds=.05};f.Azure.Mode="wait";using var c=f.CreateClient();using var r=await FoundryWorkflowTests.Submit(c,false);
  Assert.Equal(HttpStatusCode.ServiceUnavailable,r.StatusCode);Assert.Contains("AZURE_TIMEOUT",await r.Content.ReadAsStringAsync());Assert.Equal(0,f.Repository.Saves);
  using var cancelled=new FoundryFactory();cancelled.Azure.Mode="wait";using var cc=cancelled.CreateClient();using var token=new CancellationTokenSource();
  var pending=cc.PostAsJsonAsync("/api/v1/extractions",new ClinicalExtractionRequest(FoundryWorkflowTests.Note),token.Token);
  await cancelled.Azure.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));token.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>pending);Assert.Equal(0,cancelled.Repository.Saves);
 }
}
