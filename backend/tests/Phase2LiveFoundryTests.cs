using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Security;
using Apollo.Backend.Storage;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Apollo.Backend.Tests;

public sealed class Phase2LiveFoundryFactAttribute : FactAttribute
{
    public Phase2LiveFoundryFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("APOLLO_PHASE2_LIVE_FOUNDRY") is not ("ApiKey" or "EntraId")
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION")))
            Skip = "Explicit single-request synthetic Foundry qualification and disposable PostgreSQL required.";
    }
}

// Tests only: real Foundry transport, real PostgreSQL and the unchanged application workflow.
public sealed class Phase2LiveFoundryTests
{
    private sealed class OneRequest : DelegatingHandler
    {
        public int Calls;
        public int? Status;
        public string? RequestId;
        public double LatencyMs;
        public OneRequest() : base(new SocketsHttpHandler { AllowAutoRedirect = false }) { }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Interlocked.Increment(ref Calls) != 1) throw new InvalidOperationException("Live probe request limit exceeded before dispatch.");
            var watch = Stopwatch.StartNew();
            try
            {
                var response = await base.SendAsync(request, ct); Status = (int)response.StatusCode;
                foreach (string header in new[] { "apim-request-id", "x-request-id", "x-ms-request-id", "request-id" })
                    if (response.Headers.TryGetValues(header, out var values)) { RequestId = values.FirstOrDefault(); break; }
                return response;
            }
            finally { LatencyMs = watch.Elapsed.TotalMilliseconds; }
        }
    }

    [Phase2LiveFoundryFact]
    public async Task OneAuthorizedLiveTextExecution_PersistsAndReplaysWithoutAnotherRequest()
    {
        string mode = Environment.GetEnvironmentVariable("APOLLO_PHASE2_LIVE_FOUNDRY")!;
        string directory = Environment.GetEnvironmentVariable("APOLLO_EVALUATION_OUTPUT_ROOT") ?? throw new InvalidOperationException("Fresh evidence directory required.");
        Directory.CreateDirectory(directory);
        var config = new ConfigurationBuilder().AddUserSecrets(typeof(Program).Assembly, optional: false).AddEnvironmentVariables().Build();
        var settings = config.GetSection("Foundry").Get<FoundryOptions>() ?? throw new InvalidOperationException("Foundry settings missing.");
        settings.AuthenticationMode = mode; settings.MaxRetries = 0; settings.MaxEvidenceRepairRetries = 0;
        settings.MaxCompletionTokens = 6000; settings.TimeoutSeconds = 90;
        Assert.Null(ProviderRoutingPolicy.ConfigurationFault(settings));
        string azureCli = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ApolloTools", "AzureCLI", "bin");
        if (Directory.Exists(azureCli)) Environment.SetEnvironmentVariable("PATH", azureCli + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
        var credential = new DefaultAzureCredential(new DefaultAzureCredentialOptions
        { ExcludeInteractiveBrowserCredential = true, ExcludeManagedIdentityCredential = true, CredentialProcessTimeout = TimeSpan.FromSeconds(15) });
        await using var database = new IsolatedDatabase(); await database.Initialize();
        var setup = new SqlExtractionRepository(database.ConnectionString, NullLogger<SqlExtractionRepository>.Instance, autoInitializeSchema: true);
        await setup.EnsureSchemaAsync();
        var repository = new SqlExtractionRepository(database.ConnectionString, NullLogger<SqlExtractionRepository>.Instance, autoInitializeSchema: false);
        // Explicit synthetic test key, not a runtime Production fallback or an institutional key.
        string testKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var ledger = new SqlInferenceExecutionLedger(database.ConnectionString, testKey);
        var environment = new HostApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Production" }).Environment;
        var privacy = new SyntheticDataPrivacyPolicy(environment, new ConfigurationBuilder().Build(), Options.Create(new SyntheticDataPrivacyOptions()));
        using var handler = new OneRequest(); using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var workflow = new ExtractionWorkflow(new FoundryClinicalExtractor(http, Options.Create(settings), credential),
            new ClinicalResultValidator(), repository, Options.Create(settings), Options.Create(new ExtractionOptions { MaxFoundryCallsPerJob = 1 }),
            NullLogger<ExtractionWorkflow>.Instance, new FoundryCircuitBreaker(TimeProvider.System), privacy, ledger, environment);
        const string text = "Start metformin 500 mg orally twice daily for 14 days. Order complete blood count tomorrow.";
        Guid execution = Guid.NewGuid(); string correlation = Guid.NewGuid().ToString("D");
        string? failure = null; bool saved = false, replayed = false; string? actualModel = null;
        try
        {
            var result = await workflow.ExtractAndSaveAsync(text, correlation, "text", null, default, durableExtractionId: execution);
            Assert.True(result.Saved); Assert.False(result.ValidationSummary.HasErrors);
            Assert.NotEmpty(result.Medications); Assert.NotEmpty(result.Investigations);
            Assert.True(result.ModelMetadata.InferenceExecuted); actualModel = result.ModelMetadata.Model; saved = true;
            Assert.NotNull(await repository.GetExtractionAsync(result.ExtractionId));
            var replay = await workflow.ExtractAndSaveAsync(text, correlation, "text", null, default, durableExtractionId: execution);
            Assert.Equal(result.ExtractionId, replay.ExtractionId); Assert.Equal(1, handler.Calls); replayed = true;
        }
        catch (Exception error) { failure = error is ClinicalExtractionException clinical ? clinical.Code : error.GetType().Name; throw; }
        finally
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "foundry-" + mode + ".json"), JsonSerializer.Serialize(new
            {
                provider = "MicrosoftFoundry", authenticationMode = mode, endpointHost = new Uri(settings.Endpoint!).Host,
                deployment = settings.EffectiveDeployment, targetModel = settings.TargetModel, actualModel,
                requestId = handler.RequestId, responseStatus = handler.Status, latencyMs = handler.LatencyMs,
                httpRequests = handler.Calls, requestLimit = 1, retries = 0, savedToDisposablePostgres = saved,
                inferenceExecuted = saved, replayWithoutNewInference = replayed, synthetic = true, failure,
                limitation = "Does not approve institutional identity, production key custody, clinical corpus or token refresh across expiry."
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
