using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Emr;
using Apollo.Backend.Models;
using Apollo.Backend.Storage;
using Apollo.Backend.Workspace;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Apollo.Backend.Tests;

public sealed class WorkspaceTestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Guid.TryParse(Request.Headers["X-Test-Subject"], out var subject)) return Task.FromResult(AuthenticateResult.NoResult());
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", subject.ToString()),
            new Claim("iss", "apollo-local-emr"), new Claim("roles", "Doctor")], EmrAuth.Scheme, "sub", "roles"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(user, Scheme.Name)));
    }
}
public sealed class SyntheticRecommendations : IRecommendationSource, IIncomingRecommendationsSource
{
    public static readonly Guid Subject = Guid.Parse("ee81f43a-3c14-4f97-8600-e6e105ba1046");
    public string Text = FoundryWorkflowTests.Note;
    public RecommendationSnapshot? Override;
    public Func<Guid, IncomingRecommendationQuery, IncomingRecommendationsPage>? QueueHandler;
    public Exception? QueueFailure;
    public WorkspaceSourceHealth? HealthOverride;
    public int WriteCalls;
    public sealed record SyntheticQueueRow(Guid SubjectId, string Uhid, string OpNumber, string OpNoteId, string Message, DateTimeOffset CreatedAtUtc, DateTimeOffset? UpdatedAtUtc = null);
    public List<SyntheticQueueRow>? QueueRows;

    public Task<IncomingRecommendationsPage> ListIncoming(Guid subject, IncomingRecommendationQuery query, CancellationToken ct)
    {
        if (QueueFailure is not null) throw QueueFailure;
        if (QueueHandler is not null) return Task.FromResult(QueueHandler(subject, query));

        var rows = QueueRows ?? [
            new(Subject, "SYN-100", "OP-10", "note-A", Text, DateTimeOffset.UtcNow.AddMinutes(-15)),
            new(Subject, "SYN-100", "OP-10", "note-B", "Order a CBC today.", DateTimeOffset.UtcNow.AddMinutes(-30)),
            new(Subject, "SYN-100", "OP-20", "note-C", "", DateTimeOffset.UtcNow.AddMinutes(-45)),
        ];

        string? search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim();
        var filtered = rows
            .Where(r => r.SubjectId == subject)
            .Where(r => r.CreatedAtUtc >= query.FromUtc && r.CreatedAtUtc < query.ToUtc)
            .Where(r => search is null
                || r.Uhid.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.OpNumber.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.OpNoteId.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.Message.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.CreatedAtUtc)
            .ThenByDescending(r => r.OpNoteId, StringComparer.Ordinal)
            .ToList();

        int total = filtered.Count;
        int offset = query.Offset > 0 ? query.Offset : (query.Page - 1) * query.PageSize;
        var pageItems = filtered
            .Skip(offset)
            .Take(query.PageSize)
            .Select(r => new IncomingRecommendationItem(
                new IncomingRecommendationIdentity("synthetic.workspace", r.OpNumber, r.OpNoteId),
                IncomingRecommendationFormatting.MaskUhid(r.Uhid),
                r.OpNumber,
                r.OpNoteId,
                IncomingRecommendationFormatting.BuildPreview(r.Message, isJsonb: false),
                r.CreatedAtUtc.ToUniversalTime()))
            .ToList();
        int totalPages = total == 0 ? 0 : (int)Math.Ceiling(total / (double)query.PageSize);
        return Task.FromResult(new IncomingRecommendationsPage(
            pageItems, query.Page, query.PageSize, total, totalPages,
            query.FromUtc, query.ToUtc, DateTimeOffset.UtcNow, "synthetic.workspace", "Connected",
            query.PageSize, offset, query.WindowHours));
    }

    public Task<WorkspaceSourceHealth> CheckSourceHealth(CancellationToken ct)
    {
        if (HealthOverride is not null) return Task.FromResult(HealthOverride);
        if (QueueFailure is not null)
            return Task.FromResult(new WorkspaceSourceHealth("Unavailable", "Synthetic", true, DateTimeOffset.UtcNow, "Unable to connect to the clinical database."));
        return Task.FromResult(new WorkspaceSourceHealth("Connected", "Synthetic", true, DateTimeOffset.UtcNow, "Connected to synthetic test fixture."));
    }
    public Task<PatientVisits?> Search(Guid subject, string uhid, CancellationToken ct) => Task.FromResult<PatientVisits?>(
        Override is { } record && subject == Subject && record.Uhid == uhid
        ? new(uhid, [new(record.OpNumber, record.OpNoteId, record.VisitDate)]) :
        subject != Subject || uhid is not ("SYN-100" or "SYN-EMPTY") ? null :
        new(uhid, uhid == "SYN-EMPTY" ? [] : [new("OP-10", "note-A", DateTimeOffset.UtcNow),
            new("OP-10", "note-B", DateTimeOffset.UtcNow), new("OP-20", "note-C", DateTimeOffset.UtcNow)]));
    public Task<PatientVisits?> SearchByOpNumber(Guid subject, string opNumber, CancellationToken ct)
    {
        if (Override is { } record && subject == Subject && record.OpNumber == opNumber)
            return Task.FromResult<PatientVisits?>(new(record.Uhid, [new(record.OpNumber, record.OpNoteId, record.VisitDate)]));
        if (subject != Subject) return Task.FromResult<PatientVisits?>(null);
        var visits = opNumber switch
        {
            "OP-10" => new OpRecord[] { new("OP-10", "note-A", DateTimeOffset.UtcNow), new("OP-10", "note-B", DateTimeOffset.UtcNow) },
            "OP-20" => new OpRecord[] { new("OP-20", "note-C", DateTimeOffset.UtcNow) },
            _ => null
        };
        return Task.FromResult<PatientVisits?>(visits is null ? null : new("SYN-100", visits));
    }
    public async Task<RecommendationSnapshot?> Load(Guid subject, string uhid, string opNumber, string opNoteId, CancellationToken ct)
    {
        if (Override is { } record && subject == Subject && record.Uhid == uhid && record.OpNumber == opNumber && record.OpNoteId == opNoteId) return record;
        var visits = await Search(subject, uhid, ct);
        var visit = visits?.Visits.FirstOrDefault(v => v.OpNumber == opNumber && v.OpNoteId == opNoteId);
        if (visit is null) return null;
        string text = opNoteId == "note-C" ? "" : Text;
        return new(uhid, opNumber, opNoteId, visit.VisitDate, text, EmrHash.Text(text), EmrHash.Text(text));
    }
}
public sealed class WorkspaceFactory : WebApplicationFactory<Program>
{
    public readonly SimulatedAzure Azure = new();
    public readonly TrackingRepository Repository = new();
    public readonly SyntheticRecommendations Source = new();
    public bool CloudApproved = true;
    public bool DisableCloud;
    public bool AllowPartialExport;
    public bool ExportEnabled = true;
    public Apollo.Backend.Exports.IClinicalExportAudit? ExportAudit;
    public string ValidationMode = "Strict";
    public string? DatabaseConnection;
    public string? HospitalSchema;
    public bool UseEhis;
    public Dictionary<string,string?> ExtraConfiguration = [];
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> {
            ["Security:LocalDemoMode"] = "true", ["ClinicalWorkspace:CloudProcessingApproved"] = CloudApproved.ToString(),
            ["ClinicalWorkspace:CloudApprovalReference"] = CloudApproved ? "OFFLINE-SYNTHETIC-TEST-ONLY" : "",
            ["ConnectionStrings:Postgres"] = DatabaseConnection ?? "Host=127.0.0.1;Database=unused",
            ["ConnectionStrings:HospitalReadOnly"] = DatabaseConnection,
            ["ClinicalWorkspace:HospitalMappingVerified"] = (HospitalSchema != null).ToString(),
            // EHIS authorization tests must not inherit the launcher's direct-read development bypass.
            ["ClinicalWorkspace:AllowDirectEhisReadInDev"] = "false",
            ["ClinicalWorkspace:SourceSchema"] = HospitalSchema,
            ["ClinicalWorkspace:Export:AllowPartiallyVerified"] = AllowPartialExport.ToString(),
            ["ClinicalWorkspace:Export:Enabled"] = ExportEnabled.ToString(),
        }).AddInMemoryCollection(ExtraConfiguration));
        builder.ConfigureServices(services => {
            services.AddSingleton<Apollo.Backend.Exports.IClinicalExportAudit>(ExportAudit ?? (DatabaseConnection is null ? new Apollo.Backend.Exports.InMemoryClinicalExportAudit() : new Apollo.Backend.Exports.SqlClinicalExportAudit(DatabaseConnection)));
            services.RemoveAll<IHostedService>(); // Never run a broker or paid background inference during tests.
            services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, WorkspaceTestAuth>("WorkspaceTest", _ => { });
            services.PostConfigure<AuthenticationOptions>(o => { o.DefaultScheme = o.DefaultAuthenticateScheme = o.DefaultChallengeScheme = "WorkspaceTest"; });
            services.AddAuthorization(o => o.AddPolicy("DoctorEmr", p => p.AddAuthenticationSchemes("WorkspaceTest").RequireAuthenticatedUser().RequireRole("Doctor")));
            services.RemoveAll<IRecommendationSource>();
            if (UseEhis) services.AddSingleton<IRecommendationSource,EhisRecommendationSource>();
            else if (HospitalSchema == null) services.AddSingleton<IRecommendationSource>(Source);
            else services.AddSingleton<IRecommendationSource, HospitalRecommendationSource>();
            services.RemoveAll<IExtractionRepository>();
            if (DatabaseConnection == null) services.AddSingleton<IExtractionRepository>(Repository);
            else services.AddSingleton<IExtractionRepository>(sp => new SqlExtractionRepository(DatabaseConnection, sp.GetRequiredService<ILogger<SqlExtractionRepository>>(), true));
            services.RemoveAll<IInferenceExecutionLedger>();
            if (DatabaseConnection == null) services.AddSingleton<IInferenceExecutionLedger, InMemoryInferenceExecutionLedger>();
            else services.AddSingleton<IInferenceExecutionLedger>(new SqlInferenceExecutionLedger(DatabaseConnection, "synthetic-workspace-key", TimeProvider.System));
            services.AddHttpClient<IFoundryClinicalExtractor, FoundryClinicalExtractor>().ConfigurePrimaryHttpMessageHandler(() => Azure);
            services.PostConfigure<FoundryOptions>(o => {
                o.Endpoint = "https://synthetic.openai.azure.com/openai/v1/"; o.DeploymentName = o.Deployment = o.TargetModel = "gpt-6.1-sol";
                o.ApiKey = "synthetic-key"; o.AuthenticationMode = "ApiKey"; o.MaxRetries = o.MaxEvidenceRepairRetries = 0;
                 o.TimeoutSeconds = 2;
            });
            services.PostConfigure<ExtractionOptions>(o => {
                o.Provider = "MicrosoftFoundry";
                o.DisableCloudInference = DisableCloud; o.ValidationMode = ValidationMode; o.MaxFoundryCallsPerJob = 1;
            });
        });
    }
    public HttpClient AuthorizedClient(Guid? subject = null) {
        var client = CreateClient(); client.DefaultRequestHeaders.Add("X-Test-Subject", (subject ?? SyntheticRecommendations.Subject).ToString()); return client;
    }
    public static async Task Csrf(HttpClient client) {
        var token = await client.GetFromJsonAsync<JsonElement>("/api/v1/emr/auth/csrf");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", token.GetProperty("token").GetString());
    }
    public const string Base = "/api/v1/emr/clinical-workspace";
    public static async Task<RecommendationSnapshot> Load(HttpClient client, string note = "note-A", string op = "OP-10") =>
        (await client.GetFromJsonAsync<RecommendationSnapshot>($"{Base}/recommendations?uhid=SYN-100&opNumber={op}&opNoteId={note}"))!;
    public static ExtractRecommendationRequest Request(RecommendationSnapshot source) => new(source.Uhid, source.OpNumber, source.OpNoteId, source.SourceHash, source.SourceVersion);
    public static string ResultUrl(RecommendationSnapshot source) => $"{Base}/result?uhid={source.Uhid}&opNumber={source.OpNumber}&opNoteId={source.OpNoteId}&sourceHash={source.SourceHash}&sourceVersion={source.SourceVersion}";
}

public class ClinicalWorkspaceTests
{
    [Theory]
    [InlineData("SYN-100", 3)] [InlineData("SYN-EMPTY", 0)]
    public async Task Search_ExactAuthorizedPatient_MultipleOpAndNoteIdentities_NoInference(string uhid, int count) {
        using var f = new WorkspaceFactory(); using var c = f.AuthorizedClient();
        var patient = (await c.GetFromJsonAsync<PatientVisits>($"{WorkspaceFactory.Base}/patients?uhid={uhid}"))!;
        Assert.Equal(uhid, patient.Uhid); Assert.Equal(count, patient.Visits.Count); Assert.Equal(0, f.Azure.Calls);
        if (count > 0) Assert.Equal(2, patient.Visits.Count(v => v.OpNumber == "OP-10"));
    }
    [Fact]
    public async Task Search_InvalidUnauthorizedAndUnauthenticated_FailClosed() {
        using var f = new WorkspaceFactory(); using var c = f.AuthorizedClient();
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(WorkspaceFactory.Base + "/patients?uhid=missing")).StatusCode);
        using var denied = f.AuthorizedClient(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await denied.GetAsync(WorkspaceFactory.Base + "/patients?uhid=SYN-100")).StatusCode);
        using var anonymous = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(WorkspaceFactory.Base + "/patients?uhid=SYN-100")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync(WorkspaceFactory.Base + "/patients?uhid=%20")).StatusCode);
    }
    [Fact]
    public async Task Source_ExactRecordAndEmptyRecommendations_RejectsCrossOp() {
        using var f = new WorkspaceFactory(); using var c = f.AuthorizedClient();
        var note = await WorkspaceFactory.Load(c); Assert.Equal(FoundryWorkflowTests.Note, note.Recommendations);
        Assert.Empty((await WorkspaceFactory.Load(c, "note-C", "OP-20")).Recommendations);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(WorkspaceFactory.Base + "/recommendations?uhid=SYN-100&opNumber=OP-20&opNoteId=note-A")).StatusCode);
        Assert.Equal(0, f.Azure.Calls);
    }
    [Fact]
    public async Task Extract_ClickContract_RetrievesTrustedSnapshot_PersistsProvenance_Deduplicates() {
        using var f = new WorkspaceFactory(); using var c = f.AuthorizedClient(); await WorkspaceFactory.Csrf(c);
        var note = await WorkspaceFactory.Load(c);
        for (int i = 0; i < 2; i++) {
            using var response = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note));
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            var result = (await response.Content.ReadFromJsonAsync<WorkspaceResult>())!;
            Assert.Equal("Completed", result.State); Assert.True(result.Extraction!.Saved);
            Assert.Equal("MicrosoftFoundry", result.Extraction.ModelMetadata.FinalExecutedProvider);
            Assert.Equal("gpt-6.1-sol-2026-09-29", result.Extraction.ModelMetadata.Model);
            Assert.Equal(note.OpNoteId, result.Extraction.ModelMetadata.SourceIdentity!.OpNoteId);
            Assert.Equal(note.SourceHash, result.Extraction.ModelMetadata.SourceIdentity.SourceHash);
            Assert.Contains(result.Extraction.Medications, m => m.Name == "metformin" && m.Dose == "two tablets");
        }
        Assert.Equal(1, f.Azure.Calls); Assert.Equal(1, f.Repository.Saves);
        var saved = (await c.GetFromJsonAsync<WorkspaceResult>(WorkspaceFactory.ResultUrl(note)))!;
        Assert.NotNull(saved.Extraction); Assert.Equal(1, f.Azure.Calls);
        using var unauthorized = f.AuthorizedClient(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await unauthorized.GetAsync(WorkspaceFactory.ResultUrl(note))).StatusCode);
    }
    [Fact]
    public async Task Extract_RejectsCsrfStaleSourceEmptyAndUnapprovedCloud_BeforeInference() {
        using var f = new WorkspaceFactory { CloudApproved = false }; using var c = f.AuthorizedClient();
        var note = await WorkspaceFactory.Load(c);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note))).StatusCode);
        await WorkspaceFactory.Csrf(c);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note) with { SourceHash = "stale" })).StatusCode);
        var empty = await WorkspaceFactory.Load(c, "note-C", "OP-20");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(empty))).StatusCode);
        Assert.Equal(0, f.Azure.Calls); }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FoundryFailureAndKillSwitch_NeverFallback(bool disabled) {
        using var f = new WorkspaceFactory { DisableCloud = disabled }; f.Azure.Status = HttpStatusCode.ServiceUnavailable;
        using var c = f.AuthorizedClient(); await WorkspaceFactory.Csrf(c); var note = await WorkspaceFactory.Load(c);
        using var response = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode); Assert.Equal(0, f.Repository.Saves);
        Assert.Equal(disabled ? 0 : 1, f.Azure.Calls);
        var status = (await c.GetFromJsonAsync<WorkspaceResult>(WorkspaceFactory.ResultUrl(note)))!;
        Assert.Null(status.Extraction); Assert.Equal("NotCompleted", status.State);
    }
    [Fact]
    public async Task ConcurrentSubmission_OnlyOneProviderRequest_UnknownOutcomeRequiresRecovery() {
        using var f = new WorkspaceFactory(); f.Azure.Mode = "wait";
        using var c = f.AuthorizedClient(); await WorkspaceFactory.Csrf(c); var note = await WorkspaceFactory.Load(c);
        var first = c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note));
        await f.Azure.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        using var duplicate = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode); using var failed = await first;
        Assert.False(failed.IsSuccessStatusCode); Assert.Equal(1, f.Azure.Calls); }
    [Fact]
    public async Task SourceChange_PreventsReadingOldResultAndNeverMixesNotes() {
        using var f = new WorkspaceFactory(); using var c = f.AuthorizedClient(); await WorkspaceFactory.Csrf(c);
        var note = await WorkspaceFactory.Load(c); f.Source.Text = "Order a CBC today.";
        Assert.Equal(HttpStatusCode.Conflict, (await c.GetAsync(WorkspaceFactory.ResultUrl(note))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note))).StatusCode);
        Assert.Equal(0, f.Azure.Calls);
        Assert.NotEqual(ClinicalWorkspaceEndpoints.ExecutionId(note), ClinicalWorkspaceEndpoints.ExecutionId(note with { OpNoteId = "note-B" }));
    }
    [Fact]
    public async Task HospitalSource_UnverifiedMappingFailsClosedWithoutConnection() {
        var source = new HospitalRecommendationSource(new ConfigurationBuilder().Build());
        var error = await Assert.ThrowsAsync<ClinicalExtractionException>(() => source.Search(Guid.NewGuid(), "UHID", default));
        Assert.Equal("HOSPITAL_SOURCE_NOT_VERIFIED", error.Code);
    }
    [Fact]
    public async Task InvalidEvidence_IsTerminal_NoFallbackOrPaidReinference() {
        using var f = new WorkspaceFactory(); f.Azure.Mode = "invalid-evidence";
        using var c = f.AuthorizedClient(); await WorkspaceFactory.Csrf(c); var note = await WorkspaceFactory.Load(c);
        for (int i = 0; i < 2; i++) {
            using var response = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        }
        Assert.Equal(1, f.Azure.Calls); Assert.Equal(0, f.Repository.Saves);
    }
    [Fact]
    public async Task FactLevelResilient_QuarantinesUnsupportedDose_PersistsPartialVerification() {
        using var f = new WorkspaceFactory { ValidationMode = "FactLevelResilient" }; f.Azure.Mode = "cross-drug";
        using var c = f.AuthorizedClient(); await WorkspaceFactory.Csrf(c); var note = await WorkspaceFactory.Load(c);
        using var response = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var result = (await response.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("Partially Verified", result.State); Assert.True(result.Extraction!.Saved);
        Assert.DoesNotContain(result.Extraction.Medications, m => m.Name == "amlodipine" && m.Strength == "500 mg");
        Assert.Equal("FactLevelResilient", result.Extraction.ModelMetadata.ValidationMode);
        Assert.True(result.Extraction.ValidationSummary.Audit!.RemovedAttributesCount > 0);
        Assert.Equal(1, f.Azure.Calls); }
    [Fact]
    public async Task DirectOpLookup_ReturnsAllMatchingNotes_AndEnforcesValidationAndAccess() {
        using var f = new WorkspaceFactory();
        using var c = f.AuthorizedClient();
        var visits = await c.GetFromJsonAsync<PatientVisits>(WorkspaceFactory.Base + "/encounters?opNumber=OP-10");
        Assert.NotNull(visits);
        Assert.Equal("SYN-100", visits!.Uhid);
        Assert.Equal(["note-A", "note-B"], visits.Visits.Select(v => v.OpNoteId).ToArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync(WorkspaceFactory.Base + "/encounters?opNumber=%20")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync(WorkspaceFactory.Base + "/encounters?opNumber=OP-MISSING")).StatusCode);
        using var other = f.AuthorizedClient(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(WorkspaceFactory.Base + "/encounters?opNumber=OP-10")).StatusCode);
    }
}
