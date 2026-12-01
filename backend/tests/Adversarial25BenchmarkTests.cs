using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Emr;
using Apollo.Backend.Models;
using Apollo.Backend.Storage;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Apollo.Backend.Tests;

public sealed class Adversarial25FactAttribute : FactAttribute
{
    public Adversarial25FactAttribute()
    {
        if (Environment.GetEnvironmentVariable("AP25_PHASE") is not ("baseline" or "after" or "final"))
            Skip = "Explicit AP25_PHASE required; dedicated localhost:55425 benchmark database only.";
    }
}

/// <summary>Source -> real signed-note ingestion -> EmrConsumer -> ExtractionWorkflow
/// -> actual ONNX + safety pipeline -> PostgreSQL -> authorized REST round trip.
/// No model outputs or gold annotations are substituted into extraction.</summary>
public sealed class Adversarial25BenchmarkTests
{
    private const string Run = "apollo-adversarial-25-v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static string Root => Path.GetFullPath(Path.Combine(Evaluation.HeldOutBenchmarkRunner.Backend, ".."));
    private static string Dir => Path.Combine(Root, "tests", "clinical-benchmark-25");
    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    private static Guid Id(string s) => new(SHA256.HashData(Encoding.UTF8.GetBytes(s)).AsSpan(0, 16));
    private sealed class ForbiddenFoundry : IFoundryClinicalExtractor
    {
        public string ProviderName => "MicrosoftFoundry";
        public Task<FoundryExtraction> ExtractAsync(string source, CancellationToken ct) =>
            throw new InvalidOperationException("AP25: LIVE FOUNDRY INFERENCE IS FORBIDDEN");
    }
    private sealed class CaptureLocal(IServiceProvider sp) : ILocalClinicalExtractor
    {
        public string ProviderName => "LocalOnnx";
        public int Calls;
        public ClinicalExtractionResponse? Last;
        public Task<ClinicalExtractionResponse> ExtractAsync(string source, string correlationId, CancellationToken ct) => ExtractAsync(source, correlationId, false, ct);
        public async Task<ClinicalExtractionResponse> ExtractAsync(string source, string correlationId, bool allowVerifiedSyntheticIdentifiers, CancellationToken ct)
        {
            Calls++;
            Last = await new OnnxClinicalExtractor(sp).ExtractAsync(source, correlationId, allowVerifiedSyntheticIdentifiers, ct);
            return Last;
        }
    }

    [Adversarial25Fact]
    public async Task ExecuteRealPipeline_AndRetainIsolatedEvidence()
    {
        string phase = Environment.GetEnvironmentVariable("AP25_PHASE")!;
        string connection = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION") ?? "";
        var target = new NpgsqlConnectionStringBuilder(connection);
        Assert.Equal("127.0.0.1", target.Host); Assert.Equal(55425, target.Port);
        Assert.Equal("cx_audit_test_benchmark25", target.Database); Assert.Equal("benchmark25_admin", target.Username);
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Dir, "manifest.json")));
        using var freeze = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(Dir, "annotations", "freeze.json")));
        Assert.Equal(freeze.RootElement.GetProperty("manifestSha256").GetString(), Hash(await File.ReadAllTextAsync(Path.Combine(Dir, "manifest.json"))));
        foreach (var reference in freeze.RootElement.GetProperty("annotations").EnumerateArray())
            Assert.Equal(reference.GetProperty("sha256").GetString(), Hash(await File.ReadAllTextAsync(Path.Combine(Dir, reference.GetProperty("file").GetString()!))));
        if (phase == "final") Assert.True(File.Exists(Path.Combine(Dir, "results", "implementation-freeze.json")), "Freeze implementation before final subset.");
        var repo = new SqlExtractionRepository(connection, NullLogger<SqlExtractionRepository>.Instance);
        await repo.EnsureSchemaAsync();
        await using var db = new NpgsqlConnection(connection); await db.OpenAsync();
        foreach (string migration in new[] { "V0009__doctor_emr.sql", "V0010__stage16_schema_recovery_and_inference_ledger.sql" })
            await EmrStore.Execute(db, await File.ReadAllTextAsync(Path.Combine(Root, "backend", "db", "platform", "migrations", migration)));
        await EmrStore.Execute(db, await File.ReadAllTextAsync(Path.Combine(Dir, "seed", "schema.sql")));
        var allCases = manifest.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.Clone()).ToArray();
        Assert.Equal(25, allCases.Length);
        await using (var tx = await db.BeginTransactionAsync())
        {
            foreach (var c in allCases)
            {
                string caseId = c.GetProperty("caseId").GetString()!;
                string source = await File.ReadAllTextAsync(Path.Combine(Dir, c.GetProperty("file").GetString()!));
                Assert.Equal(c.GetProperty("sha256").GetString(), Hash(source));
                Assert.True(source.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length >= 500);
                await EmrStore.Execute(db, """
                    INSERT INTO wards.opnotes(opnumber,opnotesid,createdby,createddate,updatedby,updateddate,locationid,recommendations,test_run_id,source_sha256)
                    VALUES(@patient,@case,'synthetic-benchmark',@date,'synthetic-benchmark',@date,'SYNTHETIC-ONLY',@source,@run,@hash)
                    ON CONFLICT(opnotesid) DO NOTHING
                    """, default, tx, ("patient", c.GetProperty("patientId").GetString()), ("case", caseId),
                    ("date", new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero)), ("source", source), ("run", Run), ("hash", Hash(source)));
            }
            await tx.CommitAsync();
        }
        await using (var count = EmrStore.Command(db, "SELECT count(*)::int FROM wards.opnotes WHERE test_run_id=@run", null, ("run", Run)))
            Assert.Equal(25, (int)(await count.ExecuteScalarAsync())!);
        Guid doctor = Id(Run + "doctor"); string login = "doctor.benchmark25@apollo.local";
        await EmrStore.Execute(db, "INSERT INTO emr_doctors(id,login,display_name,role,password_hash) VALUES(@id,@login,'Synthetic Benchmark Doctor','Doctor',@hash) ON CONFLICT(login) DO NOTHING",
            default, null, ("id", doctor), ("login", login), ("hash", new PasswordHasher<string>().HashPassword(login, "SyntheticBenchmark25Only!")));
        CaptureLocal? captured = null;
        using var original = new Stage9EmrFactory { DatabaseConnection = connection, DisableMessagingService = true };
        using var factory = original.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.PostConfigure<LocalClinicalPipelineOptions>(o => { o.PipelineVersion = "CandidateV2"; o.TimeoutSeconds = 300; });
            s.PostConfigure<ExtractionOptions>(o => { o.Provider = "LocalOnnx"; o.AllowDirectLocal = true; o.DirectLocalReason = "isolated_test"; o.DisableCloudInference = true; });
            s.RemoveAll<IFoundryClinicalExtractor>(); s.AddSingleton<IFoundryClinicalExtractor, ForbiddenFoundry>();
            s.RemoveAll<ILocalClinicalExtractor>(); s.AddSingleton<ILocalClinicalExtractor>(sp => captured = new CaptureLocal(sp));
        }));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.Timeout = TimeSpan.FromMinutes(6);
        async Task<T> Post<T>(string url, object body)
        {
            string token = (await client.GetFromJsonAsync<JsonElement>("/api/v1/emr/auth/csrf")).GetProperty("token").GetString()!;
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
            request.Headers.Add("X-XSRF-TOKEN", token);
            using var response = await client.SendAsync(request);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }
        await Post<DoctorProfile>("/api/v1/emr/auth/login", new LoginRequest(login, "SyntheticBenchmark25Only!"));
        string resultDir = Path.Combine(Dir, "results", phase); Directory.CreateDirectory(resultDir);
        var rows = new List<object>();
        foreach (var c in allCases.Where(c => (c.GetProperty("split").GetString() == "sealed_final") == (phase == "final")))
        {
            string caseId = c.GetProperty("caseId").GetString()!, patient = c.GetProperty("patientId").GetString()!;
            string source;
            await using (var read = EmrStore.Command(db, "SELECT recommendations FROM wards.opnotes WHERE opnotesid=@id AND test_run_id=@run", null, ("id", caseId), ("run", Run)))
                source = (string)(await read.ExecuteScalarAsync())!;
            Assert.Equal(c.GetProperty("sha256").GetString(), Hash(source));
            Guid patientId = Id(patient), encounter = Id(c.GetProperty("encounterId").GetString()!);
            await EmrStore.Execute(db, "INSERT INTO emr_patients(id,reference,synthetic) VALUES(@id,@ref,true) ON CONFLICT(id) DO NOTHING", default, null, ("id", patientId), ("ref", patient));
            await EmrStore.Execute(db, "INSERT INTO emr_encounters(id,reference,patient_id,encounter_date,context) VALUES(@id,@ref,@patient,now(),@context) ON CONFLICT(id) DO NOTHING",
                default, null, ("id", encounter), ("ref", c.GetProperty("encounterId").GetString()), ("patient", patientId), ("context", c.GetProperty("title").GetString()));
            await EmrStore.Execute(db, "INSERT INTO emr_encounter_assignments(encounter_id,doctor_id) VALUES(@enc,@doctor) ON CONFLICT DO NOTHING", default, null, ("enc", encounter), ("doctor", doctor));
            var mapped = await EmrStore.Query<ClinicalNoteSigned>(db, """
                SELECT jsonb_build_object('eventId',o.event_id,'eventType',o.event_type,'schemaVersion',o.schema_version,'noteId',o.note_id,
                'noteVersion',o.note_version,'correlationId',o.correlation_id,'occurredAtUtc',o.occurred_at)
                FROM wards.benchmark_extraction_map m JOIN emr_outbox_events o ON o.event_id=m.event_id
                WHERE m.test_run_id=@run AND m.phase=@phase AND m.case_id=@case
                """, default, null, ("run", Run), ("phase", phase), ("case", caseId));
            ClinicalNoteSigned message;
            if (mapped.Count == 0)
            {
                var draft = await Post<NoteDto>($"/api/v1/emr/encounters/{encounter}/notes", new DraftRequest(source));
                var signed = await Post<NoteDto>($"/api/v1/emr/notes/{draft.Id}/sign", new SignRequest(draft.Version));
                message = (await EmrStore.Query<ClinicalNoteSigned>(db, """
                    SELECT jsonb_build_object('eventId',event_id,'eventType',event_type,'schemaVersion',schema_version,'noteId',note_id,
                    'noteVersion',note_version,'correlationId',correlation_id,'occurredAtUtc',occurred_at) FROM emr_outbox_events WHERE note_id=@note AND note_version=@version
                    """, default, null, ("note", signed.Id), ("version", signed.Version))).Single();
                await EmrStore.Execute(db, "INSERT INTO wards.benchmark_extraction_map(test_run_id,phase,case_id,note_id,note_version,event_id) VALUES(@run,@phase,@case,@note,@version,@event)",
                    default, null, ("run", Run), ("phase", phase), ("case", caseId), ("note", signed.Id), ("version", signed.Version), ("event", message.EventId));
            }
            else message = mapped.Single();
            var consumer = factory.Services.GetRequiredService<EmrConsumer>();
            int before = captured?.Calls ?? 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            ConsumerOutcome outcome = await consumer.Process(message, CancellationToken.None);
            var result = await repo.GetExtractionAsync(message.EventId.ToString());
            string? failure = null;
            if (result == null)
            {
                await using var err = EmrStore.Command(db, "SELECT processing_error FROM emr_outbox_events WHERE event_id=@id", null, ("id", message.EventId));
                failure = (await err.ExecuteScalarAsync())?.ToString() ?? outcome.ToString();
            }
            object? counts = null; bool duplicatePrevented = false; bool apiExact = false; bool identityExact = false;
            if (result != null)
            {
                Assert.Equal(source, result.NoteText); Assert.Equal("onnx", result.ModelMetadata.Provider); Assert.True(result.ModelMetadata.InferenceExecuted);
                var api = (await client.GetFromJsonAsync<ClinicalExtractionResponse>($"/api/v1/extractions/{result.ExtractionId}"))!;
                var queue = (await client.GetFromJsonAsync<QueueEntryDetailDto>($"/api/v1/queue/{message.NoteId}?version={message.NoteVersion}&patient={patient}"))!;
                identityExact = queue.PatientId == patientId && queue.EncounterId == encounter && queue.SourceText == source && queue.ExtractionId == message.EventId;
                Assert.True(identityExact);
                apiExact = JsonSerializer.Serialize(result, Json) == JsonSerializer.Serialize(api, Json);
                Assert.True(apiExact);
                await File.WriteAllTextAsync(Path.Combine(resultDir, caseId + ".api.json"), JsonSerializer.Serialize(api, Json));
                await File.WriteAllTextAsync(Path.Combine(resultDir, caseId + ".persisted.json"), JsonSerializer.Serialize(result, Json));
                await File.WriteAllTextAsync(Path.Combine(resultDir, caseId + ".queue.json"), JsonSerializer.Serialize(queue, Json));
                if (captured?.Last != null && captured.Calls > before)
                    await File.WriteAllTextAsync(Path.Combine(resultDir, caseId + ".post-local-validation.json"), JsonSerializer.Serialize(captured.Last, Json));
                int calls = captured?.Calls ?? 0;
                Assert.Equal(ConsumerOutcome.Completed, await consumer.Process(message, CancellationToken.None));
                duplicatePrevented = calls == (captured?.Calls ?? 0); Assert.True(duplicatePrevented);
                await using var count = EmrStore.Command(db, """
                    SELECT jsonb_build_object('runs',(SELECT count(*) FROM extraction_runs WHERE extraction_id=@id),
                    'medications',(SELECT count(*) FROM extracted_medications WHERE extraction_id=@id),
                    'investigations',(SELECT count(*) FROM extracted_investigations WHERE extraction_id=@id),
                    'quarantine',(SELECT count(*) FROM oov_quarantine_items WHERE extraction_id=@id))
                    """, null, ("id", message.EventId));
                counts = JsonSerializer.Deserialize<JsonElement>((string)(await count.ExecuteScalarAsync())!);
            }
            rows.Add(new { caseId, phase, sourceSha256 = Hash(source), outcome = outcome.ToString(), failure, elapsedMs = watch.ElapsedMilliseconds,
                actual = result, counts, apiExact, identityExact, duplicatePrevented, rawModelOutput = "NOT CAPTURED: local ONNX token scores are not a structured LLM candidate", liveFoundryCalls = 0 });
            await File.WriteAllTextAsync(Path.Combine(resultDir, "execution.json"), JsonSerializer.Serialize(rows, Json));
            Console.WriteLine($"AP25 {phase} {caseId}: {outcome}; meds={result?.Medications.Count}; invs={result?.Investigations.Count}; failure={failure}");
        }
        await File.WriteAllTextAsync(Path.Combine(Dir, "results", "environment.json"), JsonSerializer.Serialize(new {
            host = "127.0.0.1", port = 55425, database = "cx_audit_test_benchmark25", user = "benchmark25_admin", source = "wards.opnotes.recommendations",
            runId = Run, sourceRecords = 25, dedicatedCluster = true, hospitalCredentialsUsed = false, hospitalDatabaseTargeted = false,
            transport = "real signed-note REST ingestion; direct invocation of actual EmrConsumer, no live broker", liveFoundryCalls = 0,
            gptStatus = "NOT TESTED — LIVE INFERENCE APPROVAL REQUIRED", actualProvider = "LocalOnnx", model = "bc5cdr_int8", pipeline = "CandidateV2"
        }, Json));
    }
}
