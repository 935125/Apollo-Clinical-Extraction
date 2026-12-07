using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Configuration;
using Apollo.Backend.Models;
using Microsoft.Extensions.DependencyInjection;

namespace Apollo.Backend.Tests;

public class FoundryOnlyAuditTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task RequiredFoundryConfigurationIsValidatedAtStartupInEveryEnvironment(string environment)
    {
        var host = new Microsoft.Extensions.Hosting.HostApplicationBuilder(new Microsoft.Extensions.Hosting.HostApplicationBuilderSettings { EnvironmentName=environment });
        var startup = new ProviderStartupDiagnostics(host.Environment,
            Microsoft.Extensions.Options.Options.Create(new ExtractionOptions()),
            Microsoft.Extensions.Options.Options.Create(new FoundryOptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ProviderStartupDiagnostics>.Instance);
        var error = await Assert.ThrowsAsync<Microsoft.Extensions.Options.OptionsValidationException>(() => startup.StartAsync(default));
        Assert.Contains("AZURE_NOT_CONFIGURED", error.Failures);
    }
    [Fact]
    public void ShippingAssemblyContainsNoLocalEngineOrInMemoryRepository()
    {
        var assembly=typeof(ExtractionWorkflow).Assembly;
        Assert.DoesNotContain(assembly.GetReferencedAssemblies(),a=>a.Name!.Contains("Onnx",StringComparison.OrdinalIgnoreCase));
        foreach(string name in new[]{"OnnxClinicalExtractor","SlidingWindowOnnxEngine","WordPieceTokenizer","ClinicalPipelineService","InMemoryExtractionRepository","InMemoryInferenceExecutionLedger"})
            Assert.DoesNotContain(assembly.GetTypes(),t=>t.Name==name);
    }
    [Fact]
    public void ProviderTestHostCannotStartBackgroundBrokerFromDeveloperConfiguration()
    {
        using var factory = new FoundryFactory();
        Assert.DoesNotContain(factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>(), s => s is Emr.EmrMessagingService);
    }
    [Theory]
    [InlineData("{\"medications\":[],\"investigations\":[]}")]
    [InlineData("{\"medications\":[],\"investigations\":[],\"followUps\":null,\"careAdvice\":[],\"otherRecommendations\":[]}")]
    [InlineData("{\"medications\":[],\"investigations\":[],\"followUps\":[],\"careAdvice\":[],\"otherRecommendations\":[],\"extra\":true}")]
    [InlineData("null")]
    public void LiveSchemaRejectsMissingNullOrUnexpectedFields(string json)=>Assert.Throws<JsonException>(()=>ClinicalCandidateJson.ParseLive(json));
    [Fact]
    public async Task LegacyNerAndSafetyEndpointsUseOnlyConfiguredFoundry()
    {
        using var f=new FoundryFactory();using var c=f.CreateClient();
        using var ner=await c.PostAsJsonAsync("/v1/ner/predict",new ClinicalNERRequest(FoundryWorkflowTests.Note));ner.EnsureSuccessStatusCode();
        var projected=(await ner.Content.ReadFromJsonAsync<ClinicalNERResponse>())!;Assert.NotEmpty(projected.Entities);Assert.All(projected.Entities,e=>Assert.Null(e.Confidence));
        f.Azure.Status=HttpStatusCode.ServiceUnavailable;
        using var safety=await c.PostAsJsonAsync("/api/v1/safety/evaluate",new ClinicalExtractionRequest(FoundryWorkflowTests.Note));
        Assert.Equal(HttpStatusCode.ServiceUnavailable,safety.StatusCode);Assert.Equal(1,f.Repository.Saves);Assert.Equal(2,f.Azure.Calls);
    }
    [Fact]
    public async Task ExistingHistoricalResultIsPreservedAndCannotCountAsFreshSuccess()
    {
        using var f=new FoundryFactory();using var c=f.CreateClient();
        var mapped=new ClinicalResultValidator().Map(SimulatedAzure.Candidates(FoundryWorkflowTests.Note),FoundryWorkflowTests.Note,"synthetic");
        var id=Guid.NewGuid();var historical=mapped with {ExtractionId=id.ToString(),NoteText=FoundryWorkflowTests.Note,Saved=true};
        await f.Repository.SaveExtractionAsync(id.ToString(),historical);
        var before=await f.Repository.GetExtractionAsync(id.ToString());
        var error=await Assert.ThrowsAsync<ClinicalExtractionException>(()=>f.Services.GetRequiredService<ExtractionWorkflow>().ExtractAndSaveAsync(
            FoundryWorkflowTests.Note,"synthetic","emr",null,default,id));
        Assert.Equal("EXISTING_EXTRACTION_REQUIRES_REVIEW",error.Code);Assert.Equal(0,f.Azure.Calls);Assert.Equal(JsonSerializer.Serialize(before),JsonSerializer.Serialize(await f.Repository.GetExtractionAsync(id.ToString())));
    }
    [Fact]
    public void RemotePostgresRequiresVerifiedTlsAndNeverIncludesSecretsInErrors()
    {
        foreach (string insecure in new[]
        {
            "Host=db.example.invalid;Username=synthetic;Password=synthetic-secret",
            "Host=db.example.invalid;Username=synthetic;Password=synthetic-secret;SSL Mode=Disable",
            "Host=db.example.invalid;Username=synthetic;Password=synthetic-secret;SSL Mode=Allow",
            "Host=db.example.invalid;Username=synthetic;Password=synthetic-secret;SSL Mode=Prefer",
            "Host=db.example.invalid;Username=synthetic;Password=synthetic-secret;SSL Mode=Require",
            "Host=db.example.invalid;Username=synthetic;Password=synthetic-secret;SSL Mode=VerifyCA",
            "Host=db.example.invalid;Username=synthetic;Password=synthetic-secret;SSL Mode=VerifyFull;Trust Server Certificate=true",
            "Host=db.example.invalid;Username=synthetic;Password=synthetic-secret;SSL Mode=VerifyFull;TrustServerCertificate=true",
            "Host=db.example.invalid;Username=synthetic;Password=synthetic-secret;SSL Mode=VerifyFull;Root Certificate=C:\\custom-ca.pem"
        })
        {
            var error = Assert.Throws<InvalidOperationException>(() => PostgresConnectionPolicy.Normalize(insecure));
            Assert.DoesNotContain("synthetic-secret", error.Message);
        }
        string normalized=PostgresConnectionPolicy.Normalize("Host=db.example.invalid;Username=synthetic;SSL Mode=VerifyFull;Include Error Detail=true;Log Parameters=true");
        var settings=new Npgsql.NpgsqlConnectionStringBuilder(normalized);
        Assert.Equal(Npgsql.SslMode.VerifyFull,settings.SslMode);
        Assert.True(string.IsNullOrEmpty(settings.RootCertificate));
        Assert.False(settings.LogParameters);
        Assert.False(settings.IncludeErrorDetail);

        // Explicit Development mode disables certificate verification via SslMode.Require while still rejecting custom CA bundles.
        string devNormalized = PostgresConnectionPolicy.Normalize("Host=db.example.invalid;Username=synthetic;SSL Mode=VerifyFull", disableCertificateVerificationInDevelopment: true);
        var devSettings = new Npgsql.NpgsqlConnectionStringBuilder(devNormalized);
        Assert.Equal(Npgsql.SslMode.Require, devSettings.SslMode);
        Assert.True(string.IsNullOrEmpty(devSettings.RootCertificate));
        Assert.Throws<InvalidOperationException>(() => PostgresConnectionPolicy.Normalize("Host=db.example.invalid;Username=synthetic;SSL Mode=Require;Root Certificate=C:\\custom-ca.pem", disableCertificateVerificationInDevelopment: true));
    }
    [Fact]
    public void OpNumbersPreserveLeadingZerosAndCountUnicodeCharacters()
    {
        Assert.True(Workspace.OpNumberContract.IsValid("00007-A/BC"));Assert.True(Workspace.OpNumberContract.IsValid(string.Concat(Enumerable.Repeat("𠮷",50))));
        Assert.False(Workspace.OpNumberContract.IsValid(string.Concat(Enumerable.Repeat("𠮷",51))));Assert.False(Workspace.OpNumberContract.IsValid("  "));
        Assert.False(Workspace.OpNumberContract.IsValid("a\0b"));Assert.False(Workspace.OpNumberContract.IsValid("\ud800"));
    }
    [Fact]
    public void UnsupportedProviderEnumsAreRejectedBeforeResilientMapping()
    {
        var candidate=SimulatedAzure.Candidates(FoundryWorkflowTests.Note) with {FollowUps=[],CareAdvice=[],OtherRecommendations=[]};
        candidate=candidate with {Medications=candidate.Medications.Select(m=>m with {Action="invented-action"}).ToList()};
        Assert.Throws<JsonException>(()=>ClinicalCandidateJson.ParseLive(JsonSerializer.Serialize(candidate,ClinicalCandidateJson.Options)));
    }
    [Fact]
    public async Task EvidenceOffsetsRemainUtf16AgainstTheUnchangedUnicodeSource()
    {
        const string note="🙂 हिन्दी\r\nOrder a CBC today.";
        using var f=new FoundryFactory();using var c=f.CreateClient();using var response=await c.PostAsJsonAsync("/api/v1/extractions",new ClinicalExtractionRequest(note));response.EnsureSuccessStatusCode();
        var result=(await response.Content.ReadFromJsonAsync<ClinicalExtractionResponse>())!;var evidence=Assert.Single(result.Investigations).Evidence;
        Assert.Equal(note.IndexOf("Order",StringComparison.Ordinal),evidence.Start);Assert.Equal(evidence.Quote,note[evidence.Start!.Value..evidence.End!.Value]);
    }
    [Fact]
    public async Task ArbitraryCorrelationHeadersCannotCarryIdentifiersToTheProvider()
    {
        using var f=new FoundryFactory();using var c=f.CreateClient();const string untrusted="patient-contact-9876543210";
        c.DefaultRequestHeaders.Add("X-Correlation-ID",untrusted);
        using var response=await c.PostAsJsonAsync("/api/v1/extractions",new ClinicalExtractionRequest("Order a CBC today."));response.EnsureSuccessStatusCode();
        var result=(await response.Content.ReadFromJsonAsync<ClinicalExtractionResponse>())!;
        Assert.True(Guid.TryParse(result.CorrelationId,out _));Assert.DoesNotContain(untrusted,await response.Content.ReadAsStringAsync());
        Assert.All(f.Azure.CorrelationIds,id=>Assert.Equal(result.CorrelationId,id));
    }
    [PostgresFact]
    public async Task ChangingDeploymentOrPromptCannotResetTheSameJobsCallBudget()
    {
        await using var db=new IsolatedDatabase();await db.Initialize();
        var repo=new Storage.SqlExtractionRepository(db.ConnectionString,Microsoft.Extensions.Logging.Abstractions.NullLogger<Storage.SqlExtractionRepository>.Instance);await repo.EnsureSchemaAsync();
        var ledger=new Storage.SqlInferenceExecutionLedger(db.ConnectionString,"synthetic-audit-key");var id=Guid.NewGuid();
        var original=Storage.InferenceExecutionIdentity.Create(id,id,null,null,"synthetic","Order a CBC today.","MicrosoftFoundry","original","v1","v1");
        var changed=Storage.InferenceExecutionIdentity.Create(id,id,null,null,"synthetic","Order a CBC today.","MicrosoftFoundry","changed","v2","v2");
        Assert.Equal(Storage.LedgerReservationDecision.ProceedWithInference,(await ledger.ReserveOrInspectAsync(original,1,TimeSpan.FromMinutes(1),default)).Decision);
        var blocked=await ledger.ReserveOrInspectAsync(changed,1,TimeSpan.FromMinutes(1),default);
        Assert.Equal(Storage.LedgerReservationDecision.BlockedManualReconciliationRequired,blocked.Decision);Assert.Equal("EXECUTION_CONFIGURATION_CHANGED",blocked.LastErrorCode);
    }
}
