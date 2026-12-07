using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Emr;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Apollo.Backend.Tests;

/// <summary>
/// Covers all 20 incoming-recommendations queue test scenarios.
/// Mocked/in-memory unit tests ([Fact]) are separated from real PostgreSQL integration tests ([PostgresFact])
/// which exercise the DBA-proposed ehis.sp_list_opemrnotes_nlp procedure and Wards adapter on isolated fixtures.
/// </summary>
public sealed class IncomingRecommendationsQueueTests
{
    private const string QueueUrl = WorkspaceFactory.Base + "/incoming-recommendations";
    private const string QueueAliasUrl = WorkspaceFactory.Base + "/queue";
    private const string HealthUrl = WorkspaceFactory.Base + "/source-health";

    private sealed class RecordingWriteBackService : IClinicalExtractionWriteBackService
    {
        public int Calls { get; private set; }
        public Task<ClinicalJsonSaveOutcome> Save(Guid subject, RecommendationSnapshot source, Apollo.Backend.Exports.ClinicalExportDocument document, CancellationToken ct)
        {
            Calls++;
            throw new InvalidOperationException("Queue retrieval must never invoke hospital write-back.");
        }
    }

    private static List<SyntheticRecommendations.SyntheticQueueRow> SeedTimeWindowRows(DateTimeOffset nowUtc) =>
    [
        new(SyntheticRecommendations.Subject, "SYN-UHID-01", "OP-MULTI-1", "note-2", "Start atorvastatin 20 mg HS for dyslipidemia.", nowUtc.AddMinutes(-10)),
        new(SyntheticRecommendations.Subject, "SYN-UHID-01", "OP-MULTI-1", "note-1", "Continue metformin 500 mg BD after meals.", nowUtc.AddMinutes(-35)),
        new(SyntheticRecommendations.Subject, "SYN-UHID-02", "OP-3H-1", "note-3", "Order HbA1c and fasting lipid profile at 3h.", nowUtc.AddHours(-3)),
        new(SyntheticRecommendations.Subject, "SYN-UHID-03", "OP-12H-1", "note-4", "Review thyroid profile after 6 weeks.", nowUtc.AddHours(-12)),
        new(SyntheticRecommendations.Subject, "SYN-UHID-04", "OP-48H-OLD", "note-5", "Old note with recent updateddate only.", nowUtc.AddHours(-48), UpdatedAtUtc: nowUtc.AddMinutes(-2)),
        new(Guid.NewGuid(), "SYN-OTHER-DOC", "OP-OTHER-1", "note-other", "Other clinician private note.", nowUtc.AddMinutes(-5)),
    ];

    // ========================================================================
    // A. MOCKED / IN-MEMORY UNIT TESTS ([Fact])
    // ========================================================================

    [Fact]
    public async Task Mocked_1Hour_5Hour_24Hour_Windows_NewestFirst_NoFoundry_NoWriteBack()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using var f = new WorkspaceFactory();
        f.Source.QueueRows = SeedTimeWindowRows(now);
        using var c = f.AuthorizedClient();

        // 1-hour window (default + explicit)
        var oneHour = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=1"))!;
        Assert.Equal(2, oneHour.TotalCount);
        Assert.Equal(["note-2", "note-1"], oneHour.Items.Select(i => i.Identity.OpNoteId).ToArray());
        Assert.All(oneHour.Items, i => Assert.Equal("••••••••", i.MaskedUhid));
        Assert.Equal("Connected", oneHour.DatabaseStatus);

        // 5-hour window
        var fiveHours = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=5"))!;
        Assert.Equal(3, fiveHours.TotalCount);
        Assert.Equal(["note-2", "note-1", "note-3"], fiveHours.Items.Select(i => i.Identity.OpNoteId).ToArray());

        // 24-hour window (48h note excluded even though its updateddate is recent)
        var twentyFourHours = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=24"))!;
        Assert.Equal(4, twentyFourHours.TotalCount);
        Assert.Equal(["note-2", "note-1", "note-3", "note-4"], twentyFourHours.Items.Select(i => i.Identity.OpNoteId).ToArray());
        Assert.DoesNotContain(twentyFourHours.Items, i => i.Identity.OpNoteId == "note-5");
        Assert.DoesNotContain(twentyFourHours.Items, i => i.Identity.OpNoteId == "note-other");

        // Zero Foundry invocations and zero write-back mutations
        Assert.Equal(0, f.Azure.Calls);
        Assert.Equal(0, f.Source.WriteCalls);
    }

    [Fact]
    public async Task Mocked_CustomRange_StartAfterEnd_InvalidTimestamps_AndMaxRangeValidation()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using var f = new WorkspaceFactory();
        f.Source.QueueRows = SeedTimeWindowRows(now);
        using var c = f.AuthorizedClient();

        // Valid custom range capturing only the -3h note
        string from = Uri.EscapeDataString(now.AddHours(-4).ToString("O"));
        string to = Uri.EscapeDataString(now.AddHours(-2).ToString("O"));
        var custom = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?from={from}&to={to}"))!;
        Assert.Equal(1, custom.TotalCount);
        Assert.Equal("note-3", custom.Items[0].Identity.OpNoteId);

        // Start timestamp later than end timestamp -> 400
        using var inverted = await c.GetAsync($"{QueueUrl}?from={to}&to={from}");
        Assert.Equal(HttpStatusCode.BadRequest, inverted.StatusCode);
        Assert.Contains("INVALID_TIME_RANGE", await inverted.Content.ReadAsStringAsync());

        // Malformed timestamp -> 400
        using var malformed = await c.GetAsync($"{QueueUrl}?from=not-a-date&to={to}");
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);

        // Range exceeding 31-day cap -> 400
        string tooOld = Uri.EscapeDataString(now.AddDays(-60).ToString("O"));
        using var tooWide = await c.GetAsync($"{QueueUrl}?from={tooOld}&to={Uri.EscapeDataString(now.ToString("O"))}");
        Assert.Equal(HttpStatusCode.BadRequest, tooWide.StatusCode);
        Assert.Contains("TIME_RANGE_TOO_LARGE", await tooWide.Content.ReadAsStringAsync());

        // Invalid windowHours (only 1, 5, 24 allowed) -> 400
        foreach (int invalidHours in new[] { -1, 0, 2, 12, 48 })
        {
            using var badWindow = await c.GetAsync($"{QueueUrl}?windowHours={invalidHours}");
            Assert.Equal(HttpStatusCode.BadRequest, badWindow.StatusCode);
            Assert.Contains("INVALID_TIME_RANGE", await badWindow.Content.ReadAsStringAsync());
        }

        // Verify no-cache response headers on queue and health endpoints
        using var queueResp = await c.GetAsync($"{QueueUrl}?windowHours=1");
        Assert.Equal(HttpStatusCode.OK, queueResp.StatusCode);
        Assert.Contains("no-store", queueResp.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no-cache", queueResp.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);

        using var healthResp = await c.GetAsync(HealthUrl);
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);
        Assert.Contains("no-store", healthResp.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Mocked_EmptyQueue_ReturnsEmptyPage()
    {
        using var f = new WorkspaceFactory();
        f.Source.QueueRows = [];
        using var c = f.AuthorizedClient();

        var page = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=1"))!;
        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalCount);
        Assert.Equal(0, page.TotalPages);
        Assert.Equal(0, f.Azure.Calls);
    }

    [Fact]
    public async Task Mocked_DatabaseUnavailable_Returns503SafePayloadWithoutLeakingInternals()
    {
        using var f = new WorkspaceFactory();
        f.Source.QueueFailure = IncomingRecommendationFormatting.DatabaseUnavailable();
        using var c = f.AuthorizedClient();

        using var response = await c.GetAsync($"{QueueUrl}?windowHours=1");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        Assert.Contains("DATABASE_UNAVAILABLE", body);
        Assert.Contains("Unable to retrieve recommendations", body);
        Assert.DoesNotContain("Password", body, StringComparison.OrdinalIgnoreCase);

        var health = (await c.GetFromJsonAsync<WorkspaceSourceHealth>(HealthUrl))!;
        Assert.Equal("Unavailable", health.Status);
    }

    [Fact]
    public async Task Mocked_MissingListProcedureConfig_FailsClosedWithConfigurationRequired()
    {
        using var f = new WorkspaceFactory
        {
            UseEhis = true,
            ExtraConfiguration = new()
            {
                ["ClinicalWorkspace:SourceKind"] = "EhisProcedure",
                ["ClinicalWorkspace:Ehis:MappingApproved"] = "true",
                ["ClinicalWorkspace:Ehis:ProcedureReadOnlyApproved"] = "true",
                ["ClinicalWorkspace:Ehis:ApprovalReference"] = "TEST-ONLY",
                ["ClinicalWorkspace:Ehis:ExpectedReadRole"] = "reader",
                ["ClinicalWorkspace:Ehis:ListProcedure"] = "",
                ["ClinicalWorkspace:Ehis:ListProcedureApproved"] = "false",
            }
        };
        using var c = f.AuthorizedClient();

        using var response = await c.GetAsync($"{QueueUrl}?windowHours=1");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        Assert.Contains("INCOMING_QUEUE_NOT_CONFIGURED", body);
        Assert.Contains("The approved incoming-recommendations query is not configured.", body);

        var health = (await c.GetFromJsonAsync<WorkspaceSourceHealth>(HealthUrl))!;
        Assert.Equal("ConfigurationRequired", health.Status);
        Assert.False(health.QueueConfigured);
    }

    [Fact]
    public async Task Mocked_Search_Pagination_Limits_Offset_AndAliasRoute()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using var f = new WorkspaceFactory();
        f.Source.QueueRows = SeedTimeWindowRows(now);
        using var c = f.AuthorizedClient();

        // Search by preview text
        var byText = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=24&search=atorvastatin"))!;
        Assert.Single(byText.Items);
        Assert.Equal("note-2", byText.Items[0].Identity.OpNoteId);

        // Search by OP number returns both distinct notes sharing that OP
        var byOp = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueAliasUrl}?windowHours=24&search=OP-MULTI-1"))!;
        Assert.Equal(2, byOp.TotalCount);
        Assert.Equal(["note-2", "note-1"], byOp.Items.Select(i => i.Identity.OpNoteId).ToArray());

        // Pagination via page/pageSize
        var page1 = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=24&page=1&pageSize=2"))!;
        Assert.Equal(4, page1.TotalCount);
        Assert.Equal(2, page1.TotalPages);
        Assert.Equal(["note-2", "note-1"], page1.Items.Select(i => i.Identity.OpNoteId).ToArray());

        var page2 = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=24&page=2&pageSize=2"))!;
        Assert.Equal(["note-3", "note-4"], page2.Items.Select(i => i.Identity.OpNoteId).ToArray());

        // Pagination via limit/offset
        var offsetPage = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueAliasUrl}?windowHours=24&limit=2&offset=2"))!;
        Assert.Equal(["note-3", "note-4"], offsetPage.Items.Select(i => i.Identity.OpNoteId).ToArray());

        // Bounds enforcement
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"{QueueUrl}?pageSize=101")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"{QueueUrl}?pageSize=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"{QueueUrl}?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"{QueueUrl}?offset=-1")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"{QueueUrl}?offset=100001")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"{QueueUrl}?search={new string('a', 129)}")).StatusCode);
    }

    [Fact]
    public async Task Mocked_TimezoneBoundaries_UtcAndIstOffsets_MatchExactHalfOpenInterval()
    {
        var exactUtc = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero); // 15:30:00 +05:30
        using var f = new WorkspaceFactory();
        f.Source.QueueRows =
        [
            new(SyntheticRecommendations.Subject, "SYN-TZ-1", "OP-TZ", "note-before", "Before window", exactUtc.AddSeconds(-1)),
            new(SyntheticRecommendations.Subject, "SYN-TZ-1", "OP-TZ", "note-exact-start", "At exact IST start boundary", exactUtc),
            new(SyntheticRecommendations.Subject, "SYN-TZ-1", "OP-TZ", "note-exact-end", "At exact IST end boundary (excluded in [from, to))", exactUtc.AddHours(1)),
            new(SyntheticRecommendations.Subject, "SYN-TZ-1", "OP-TZ", "note-after", "After window", exactUtc.AddHours(1).AddSeconds(1)),
        ];
        using var c = f.AuthorizedClient();

        // Pass IST (+05:30) timestamps representing [10:00Z, 11:00Z)
        string fromIst = Uri.EscapeDataString("2026-12-07T15:30:00+05:30");
        string toIst = Uri.EscapeDataString("2026-12-07T16:30:00+05:30");
        var page = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?from={fromIst}&to={toIst}"))!;
        Assert.Single(page.Items);
        Assert.Equal("note-exact-start", page.Items[0].Identity.OpNoteId);
        Assert.Equal(exactUtc, page.Items[0].ReceivedAtUtc);
    }

    [Fact]
    public async Task Mocked_EhisSelected_NeverFallsBackToWardsOrSynthetic_AndNeverInvokesWriteBack()
    {
        var writeBackSpy = new RecordingWriteBackService();
        using var f = new WorkspaceFactory
        {
            UseEhis = true,
            ExtraConfiguration = new()
            {
                ["ClinicalWorkspace:SourceKind"] = "EhisProcedure",
                ["ClinicalWorkspace:HospitalMappingVerified"] = "true",
                ["ClinicalWorkspace:SourceSchema"] = "wards",
                ["ClinicalWorkspace:Ehis:MappingApproved"] = "false",
                ["ClinicalWorkspace:Ehis:ProcedureReadOnlyApproved"] = "false",
                ["ClinicalWorkspace:Ehis:ListProcedure"] = "",
                ["ClinicalWorkspace:Ehis:ListProcedureApproved"] = "false",
            }
        };
        using var customFactory = f.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton<IClinicalExtractionWriteBackService>(writeBackSpy);
        }));
        using var c = customFactory.CreateClient();
        c.DefaultRequestHeaders.Add("X-Test-Subject", SyntheticRecommendations.Subject.ToString());

        using var resp = await c.GetAsync($"{QueueUrl}?windowHours=1");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        string body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("INCOMING_QUEUE_NOT_CONFIGURED", body);
        Assert.DoesNotContain("wards.opnotes", body);
        Assert.Equal(0, writeBackSpy.Calls);
        Assert.Equal(0, f.Azure.Calls);
    }

    [Fact]
    public async Task Mocked_Unauthorized_Unauthenticated_SubjectSpoofingIgnored_AndExactNoteRetrieval()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using var f = new WorkspaceFactory();
        f.Source.QueueRows = SeedTimeWindowRows(now);

        // Anonymous rejected with 401
        using var anonymous = f.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{QueueUrl}?windowHours=1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(HealthUrl)).StatusCode);

        // Another authenticated subject cannot see primary clinician's notes even if spoofing subject query params
        using var otherClinician = f.AuthorizedClient(Guid.NewGuid());
        var spoofed = (await otherClinician.GetFromJsonAsync<IncomingRecommendationsPage>(
            $"{QueueUrl}?windowHours=24&subject={SyntheticRecommendations.Subject}&p_subject={SyntheticRecommendations.Subject}"))!;
        Assert.Empty(spoofed.Items);
        Assert.Equal(0, spoofed.TotalCount);

        // Exact note retrieval vs mismatched OP/note combination on existing Single Note endpoints
        using var c = f.AuthorizedClient();
        var noteA = await WorkspaceFactory.Load(c, "note-A", "OP-10");
        var noteB = await WorkspaceFactory.Load(c, "note-B", "OP-10");
        Assert.Equal("note-A", noteA.OpNoteId);
        Assert.Equal("note-B", noteB.OpNoteId);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"{WorkspaceFactory.Base}/recommendations?uhid=SYN-100&opNumber=OP-20&opNoteId=note-A")).StatusCode);
    }

    [Fact]
    public void PreviewFormatting_UnwrapsJsonb_HandlesTruncatedJson_AndEscapesWildcards()
    {
        Assert.Equal("Blood tests for CBP, ESR.", IncomingRecommendationFormatting.BuildPreview("""{"note": "Blood tests for CBP, ESR."}""", isJsonb: true));
        string longNote = new string('x', 400);
        string truncatedJson = "{\"note\": \"" + longNote[..300];
        string preview = IncomingRecommendationFormatting.BuildPreview(truncatedJson, isJsonb: true, maxChars: 60);
        Assert.Equal(60, preview.Length);
        Assert.EndsWith("…", preview);
        Assert.DoesNotContain("{\"note\"", preview);

        Assert.Equal(@"%50\%\_test\\%", IncomingRecommendationFormatting.EscapeLikePattern(@"50%_test\"));
        Assert.Equal("••••••••", IncomingRecommendationFormatting.MaskUhid("SYN-100"));
        Assert.Equal("Unavailable", IncomingRecommendationFormatting.MaskUhid(null));
    }

    // ========================================================================
    // B. REAL POSTGRESQL INTEGRATION TESTS ([PostgresFact])
    // ========================================================================

    internal static async Task<string> InstallProposedListProcedure(Stage20Clone clone)
    {
        string path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "db", "hospital-proposals",
            "PROPOSED__ehis_sp_list_opemrnotes_nlp_REVIEW_ONLY.sql"));
        string sql = await File.ReadAllTextAsync(path);
        int start = sql.IndexOf("CREATE OR REPLACE PROCEDURE", StringComparison.Ordinal);
        int end = sql.IndexOf("-- ============================================================================\n-- DBA PRIVILEGE", start, StringComparison.Ordinal);
        if (end < 0) end = sql.IndexOf("-- DBA PRIVILEGE HARDENING", start, StringComparison.Ordinal);
        string procSql = sql[start..end].Replace("ehis.", $"\"{clone.Schema}\".", StringComparison.Ordinal);
        await clone.Execute(procSql);
        await clone.Execute($"""
            REVOKE ALL ON PROCEDURE "{clone.Schema}".sp_list_opemrnotes_nlp(uuid, timestamptz, timestamptz, varchar, integer, integer, refcursor) FROM PUBLIC;
            GRANT EXECUTE ON PROCEDURE "{clone.Schema}".sp_list_opemrnotes_nlp(uuid, timestamptz, timestamptz, varchar, integer, integer, refcursor) TO "{clone.Role}";
            """);

        await using var c = new NpgsqlConnection(clone.ApolloConnection);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand("""
            SELECT encode(sha256(convert_to(pg_get_functiondef(p.oid),'UTF8')),'hex')
            FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
            WHERE n.nspname=@schema AND p.proname='sp_list_opemrnotes_nlp'
            """, c);
        cmd.Parameters.AddWithValue("schema", clone.Schema);
        return (string)(await cmd.ExecuteScalarAsync())!;
    }

    [PostgresFact]
    public async Task RealPostgres_EhisListProcedure_Refcursor_CreatedDate_Deduplication_Search_Pagination_ExactNote_ZeroWrites()
    {
        await using var clone = new Stage20Clone();
        await clone.Initialize(updatedDateType: "timestamptz", intId: true, jsonbMessage: true);
        string listSha = await InstallProposedListProcedure(clone);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        // Replace seeded rows with controlled time-window rows (including duplicate OP, duplicate access row,
        // old createddate with recent updateddate, and a second clinician's unauthorized row).
        await clone.Execute($"DELETE FROM \"{clone.Schema}\".assignments; DELETE FROM \"{clone.Schema}\".opemrnotes_nlp;");

        async Task InsertRow(int id, string op, string uhid, Guid subject, string noteText, DateTimeOffset created, DateTimeOffset updated, bool duplicateAccess = false)
        {
            await using var c = new NpgsqlConnection(clone.ApolloConnection);
            await c.OpenAsync();
            await using var cmd = new NpgsqlCommand($"""
                INSERT INTO "{clone.Schema}".opemrnotes_nlp (id, opnumber, message, createddate, updateddate, ai_extraction_fields)
                VALUES (@id, @op, @msg::jsonb, @created, @updated, NULL);
                INSERT INTO "{clone.Schema}".assignments (subject_id, uhid, opnumber, opnote_id, visit_date)
                VALUES (@subject, @uhid, @op, @idText, @created);
                """, c);
            cmd.Parameters.AddWithValue("id", id);
            cmd.Parameters.AddWithValue("idText", id.ToString());
            cmd.Parameters.AddWithValue("op", op);
            cmd.Parameters.AddWithValue("msg", JsonSerializer.Serialize(new { note = noteText }));
            cmd.Parameters.AddWithValue("created", created);
            cmd.Parameters.AddWithValue("updated", updated);
            cmd.Parameters.AddWithValue("subject", subject);
            cmd.Parameters.AddWithValue("uhid", uhid);
            await cmd.ExecuteNonQueryAsync();

            if (duplicateAccess)
            {
                await using var dup = new NpgsqlCommand($"""
                    INSERT INTO "{clone.Schema}".assignments (subject_id, uhid, opnumber, opnote_id, visit_date)
                    VALUES (@subject, @uhid, @op, @idText, @created);
                    """, c);
                dup.Parameters.AddWithValue("subject", subject);
                dup.Parameters.AddWithValue("uhid", uhid);
                dup.Parameters.AddWithValue("op", op);
                dup.Parameters.AddWithValue("idText", id.ToString());
                dup.Parameters.AddWithValue("created", created);
                await dup.ExecuteNonQueryAsync();
            }
        }

        await InsertRow(101, "SYN-OP-20", "SYN-UHID-20", SyntheticRecommendations.Subject, "Continue metformin 500 mg BD. Check 50%_literal.", now.AddMinutes(-40), now.AddMinutes(-40));
        await InsertRow(102, "SYN-OP-20", "SYN-UHID-20", SyntheticRecommendations.Subject, "Add atorvastatin 20 mg HS. Review in 4 weeks.", now.AddMinutes(-15), now.AddMinutes(-15));
        await InsertRow(103, "SYN-OP-3H", "SYN-UHID-3H", SyntheticRecommendations.Subject, "Order HbA1c and serum creatinine.", now.AddHours(-3), now.AddHours(-3));
        await InsertRow(104, "SYN-OP-12H", "SYN-UHID-12H", SyntheticRecommendations.Subject, "Thyronorm 50 mcg before breakfast.", now.AddHours(-12), now.AddHours(-12));
        // Old createddate (-48h) with brand new updateddate (-1m): MUST NOT appear in 1h/5h/24h windows!
        await InsertRow(105, "SYN-OP-OLD", "SYN-UHID-OLD", SyntheticRecommendations.Subject, "Old note updated recently.", now.AddHours(-48), now.AddMinutes(-1));
        // Another clinician's recent row: MUST NOT appear!
        await InsertRow(106, "SYN-OP-OTHER", "SYN-UHID-OTHER", Guid.NewGuid(), "Unauthorized clinician note.", now.AddMinutes(-5), now.AddMinutes(-5));
        // Ambiguous duplicate assignment rows: V0014 forced RLS fails closed (count(*)=1) so it must never duplicate or leak!
        await InsertRow(107, "SYN-OP-DUP", "SYN-UHID-DUP", SyntheticRecommendations.Subject, "Ambiguous duplicate assignment row.", now.AddMinutes(-8), now.AddMinutes(-8), duplicateAccess: true);

        using var f = clone.Factory(enabled: false);
        f.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedure"] = "sp_list_opemrnotes_nlp";
        f.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApproved"] = "true";
        f.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApprovalReference"] = "OFFLINE-SYNTHETIC-PROPOSAL-TEST";
        f.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureSha256"] = listSha;

        using var c = f.AuthorizedClient();

        // Health reports Connected
        var health = (await c.GetFromJsonAsync<WorkspaceSourceHealth>(HealthUrl))!;
        Assert.Equal("Connected", health.Status);
        Assert.True(health.QueueConfigured);

        // 1-hour window: returns deduplicated notes 102 then 101 (newest-first), excludes 103/104/105/106
        var h1 = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=1"))!;
        Assert.Equal(2, h1.TotalCount);
        Assert.Equal(["102", "101"], h1.Items.Select(i => i.Identity.OpNoteId).ToArray());
        Assert.All(h1.Items, i =>
        {
            Assert.Equal(EhisRecommendationSource.SystemName, i.Identity.SourceSystem);
            Assert.Equal("••••••••", i.MaskedUhid);
            Assert.DoesNotContain("{\"note\"", i.NotePreview);
        });

        // 5-hour window includes 103
        var h5 = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=5"))!;
        Assert.Equal(3, h5.TotalCount);
        Assert.Equal(["102", "101", "103"], h5.Items.Select(i => i.Identity.OpNoteId).ToArray());

        // 24-hour window includes 104, still excludes 105 (old createddate despite fresh updateddate) and 106 (other clinician)
        var h24 = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=24"))!;
        Assert.Equal(4, h24.TotalCount);
        Assert.Equal(["102", "101", "103", "104"], h24.Items.Select(i => i.Identity.OpNoteId).ToArray());

        // Parameterized search: literal % and _ must NOT act as wildcard matches for unrelated rows
        var literalWildcard = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=24&search={Uri.EscapeDataString("50%_literal")}"))!;
        Assert.Single(literalWildcard.Items);
        Assert.Equal("101", literalWildcard.Items[0].Identity.OpNoteId);

        // SQL injection string returns 0 rows cleanly (no error, no bypass)
        var sqli = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=24&search={Uri.EscapeDataString("' OR 1=1 --")}"))!;
        Assert.Empty(sqli.Items);
        Assert.Equal(0, sqli.TotalCount);

        // Pagination + empty out-of-range page still returns accurate TotalCount
        var p1 = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=24&page=1&pageSize=2"))!;
        var p2 = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=24&page=2&pageSize=2"))!;
        var pEmpty = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=24&page=9&pageSize=2"))!;
        Assert.Equal(["102", "101"], p1.Items.Select(i => i.Identity.OpNoteId).ToArray());
        Assert.Equal(["103", "104"], p2.Items.Select(i => i.Identity.OpNoteId).ToArray());
        Assert.Empty(pEmpty.Items);
        Assert.Equal(4, pEmpty.TotalCount);

        // Exact note retrieval on multi-note OP (SYN-OP-20 has 101 and 102)
        var exact102 = await Stage20Clone.Load(c, "102", "SYN-OP-20", "SYN-UHID-20");
        Assert.Equal("102", exact102.OpNoteId);
        Assert.Contains("atorvastatin", exact102.Recommendations);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"{WorkspaceFactory.Base}/recommendations?uhid=SYN-UHID-20&opNumber=SYN-OP-3H&opNoteId=102")).StatusCode);

        // Zero Foundry calls and zero hospital DB writes occurred
        Assert.Equal(0, f.Azure.Calls);
        foreach (string id in new[] { "101", "102", "103", "104", "105", "106", "107" })
            Assert.Null(await clone.Json(id));

        // Tampered SHA-256 fails closed with 503 INCOMING_QUEUE_NOT_CONFIGURED
        using var tamperedFactory = clone.Factory(enabled: false);
        tamperedFactory.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedure"] = "sp_list_opemrnotes_nlp";
        tamperedFactory.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApproved"] = "true";
        tamperedFactory.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApprovalReference"] = "OFFLINE-SYNTHETIC-PROPOSAL-TEST";
        tamperedFactory.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureSha256"] = new string('0', 64);
        using var tamperedClient = tamperedFactory.AuthorizedClient();
        using var tamperedResp = await tamperedClient.GetAsync($"{QueueUrl}?windowHours=1");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, tamperedResp.StatusCode);
        Assert.Contains("INCOMING_QUEUE_NOT_CONFIGURED", await tamperedResp.Content.ReadAsStringAsync());
    }

    [PostgresFact]
    public async Task RealPostgres_WardsAdapter_IncomingQueue_Deduplication_Search_Pagination_AndHealth()
    {
        await using var db = new IsolatedDatabase();
        await db.Initialize();
        await ClinicalWorkspacePostgresTests.Seed(db);

        // Insert a duplicate entitlement row in fixture_access for note-A to verify deduplication
        await using (var conn = new NpgsqlConnection(db.ConnectionString))
        {
            await conn.OpenAsync();
            await EmrStore.Execute(conn, """
                INSERT INTO fixture_access VALUES(@subject,'SYN-100','OP-10','note-A',now());
                """, default, null, ("subject", SyntheticRecommendations.Subject));
        }

        using var f = new WorkspaceFactory { DatabaseConnection = db.ConnectionString, HospitalSchema = db.Schema };
        using var c = f.AuthorizedClient();

        var health = (await c.GetFromJsonAsync<WorkspaceSourceHealth>(HealthUrl))!;
        Assert.Equal("Connected", health.Status);
        Assert.Equal("Wards", health.SourceKind);
        Assert.True(health.QueueConfigured);

        var page = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=1&page=1&pageSize=2"))!;
        Assert.Equal(3, page.TotalCount); // Deduplicated: note-A, note-B, note-C (not 4!)
        Assert.Equal(2, page.Items.Count);
        Assert.Equal(2, page.TotalPages);
        Assert.All(page.Items, i => Assert.Equal(HospitalRecommendationSource.SystemName, i.Identity.SourceSystem));

        var cbcMatches = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=1&search=CBC"))!;
        Assert.Equal(2, cbcMatches.TotalCount); // Both note-A and note-B mention CBC

        var exactNoteB = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=1&search=note-B"))!;
        Assert.Single(exactNoteB.Items);
        Assert.Equal("note-B", exactNoteB.Items[0].Identity.OpNoteId);
        Assert.Equal(0, f.Azure.Calls);
    }

    [PostgresFact]
    public async Task RealPostgres_EhisNaiveTimestamp_FailsClosedWithoutTimezone_AndSucceedsWithConfirmedIst()
    {
        await using var clone = new Stage20Clone();
        await clone.Initialize(updatedDateType: "timestamp", intId: true, jsonbMessage: true);
        string listSha = await InstallProposedListProcedure(clone);

        // Insert a naive Asia/Kolkata timestamp 20 minutes before current IST time
        var istZone = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "India Standard Time" : "Asia/Kolkata");
        DateTime istNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, istZone);
        DateTime recentIst = istNow.AddMinutes(-20);
        DateTime oldIst = istNow.AddHours(-3);

        await clone.Execute($"DELETE FROM \"{clone.Schema}\".assignments; DELETE FROM \"{clone.Schema}\".opemrnotes_nlp;");
        await using (var conn = new NpgsqlConnection(clone.ApolloConnection))
        {
            await conn.OpenAsync();
            foreach (var (id, op, ts, msg) in new[]
            {
                (201, "SYN-IST-1", recentIst, "IST naive timestamp within 1 hour."),
                (202, "SYN-IST-2", oldIst, "IST naive timestamp at 3 hours ago.")
            })
            {
                await using var cmd = new NpgsqlCommand($"""
                    INSERT INTO "{clone.Schema}".opemrnotes_nlp (id, opnumber, message, createddate, updateddate, ai_extraction_fields)
                    VALUES (@id, @op, @msg::jsonb, @ts, @ts, NULL);
                    INSERT INTO "{clone.Schema}".assignments (subject_id, uhid, opnumber, opnote_id, visit_date)
                    VALUES (@subject, 'SYN-UHID-IST', @op, @idText, CURRENT_TIMESTAMP);
                    """, conn);
                cmd.Parameters.AddWithValue("id", id);
                cmd.Parameters.AddWithValue("idText", id.ToString());
                cmd.Parameters.AddWithValue("op", op);
                cmd.Parameters.AddWithValue("msg", JsonSerializer.Serialize(new { note = msg }));
                cmd.Parameters.AddWithValue("ts", DateTime.SpecifyKind(ts, DateTimeKind.Unspecified));
                cmd.Parameters.AddWithValue("subject", SyntheticRecommendations.Subject);
                await cmd.ExecuteNonQueryAsync();
            }
        }

        // 1. Missing CreatedDateTimezone -> fails closed with EHIS_TIMESTAMP_TIMEZONE_UNVERIFIED
        using (var missingTz = clone.Factory(enabled: false))
        {
            missingTz.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedure"] = "sp_list_opemrnotes_nlp";
            missingTz.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApproved"] = "true";
            missingTz.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApprovalReference"] = "TEST";
            missingTz.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureSha256"] = listSha;
            missingTz.ExtraConfiguration["ClinicalWorkspace:Ehis:CreatedDateTimezone"] = "";
            using var c = missingTz.AuthorizedClient();
            using var resp = await c.GetAsync($"{QueueUrl}?windowHours=1");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
            Assert.Contains("EHIS_TIMESTAMP_TIMEZONE_UNVERIFIED", await resp.Content.ReadAsStringAsync());

            var health = (await c.GetFromJsonAsync<WorkspaceSourceHealth>(HealthUrl))!;
            Assert.Equal("ConfigurationRequired", health.Status);
        }

        // 2. Invalid/unapproved CreatedDateTimezone -> fails closed
        using (var badTz = clone.Factory(enabled: false))
        {
            badTz.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedure"] = "sp_list_opemrnotes_nlp";
            badTz.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApproved"] = "true";
            badTz.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApprovalReference"] = "TEST";
            badTz.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureSha256"] = listSha;
            badTz.ExtraConfiguration["ClinicalWorkspace:Ehis:CreatedDateTimezone"] = "America/New_York";
            using var c = badTz.AuthorizedClient();
            using var resp = await c.GetAsync($"{QueueUrl}?windowHours=1");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
            Assert.Contains("EHIS_TIMESTAMP_TIMEZONE_UNVERIFIED", await resp.Content.ReadAsStringAsync());
        }

        // 3. Confirmed Asia/Kolkata -> returns exact 1-hour IST note and expands cleanly at 5 hours
        using (var confirmedIst = clone.Factory(enabled: false))
        {
            confirmedIst.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedure"] = "sp_list_opemrnotes_nlp";
            confirmedIst.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApproved"] = "true";
            confirmedIst.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApprovalReference"] = "TEST";
            confirmedIst.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureSha256"] = listSha;
            confirmedIst.ExtraConfiguration["ClinicalWorkspace:Ehis:CreatedDateTimezone"] = "Asia/Kolkata";
            using var c = confirmedIst.AuthorizedClient();
            var h1 = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=1"))!;
            Assert.Single(h1.Items);
            Assert.Equal("201", h1.Items[0].Identity.OpNoteId);

            var h5 = (await c.GetFromJsonAsync<IncomingRecommendationsPage>($"{QueueUrl}?windowHours=5"))!;
            Assert.Equal(2, h5.TotalCount);
            Assert.Equal(["201", "202"], h5.Items.Select(i => i.Identity.OpNoteId).ToArray());
        }
    }

    [PostgresFact]
    public async Task RealPostgres_EhisMissingProcedure_MissingAccessView_AndUnreachableVpn_FailClosed()
    {
        await using var clone = new Stage20Clone();
        await clone.Initialize();

        // 1. Missing procedure in schema -> 503 INCOMING_QUEUE_NOT_CONFIGURED
        using (var missingProc = clone.Factory(enabled: false))
        {
            missingProc.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedure"] = "sp_list_opemrnotes_nlp";
            missingProc.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApproved"] = "true";
            missingProc.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApprovalReference"] = "TEST";
            missingProc.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureSha256"] = new string('a', 64);
            using var c = missingProc.AuthorizedClient();
            using var resp = await c.GetAsync($"{QueueUrl}?windowHours=1");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
            Assert.Contains("INCOMING_QUEUE_NOT_CONFIGURED", await resp.Content.ReadAsStringAsync());
        }

        // 2. Missing access view -> 503 fail closed
        string listSha = await InstallProposedListProcedure(clone);
        using (var missingView = clone.Factory(enabled: false))
        {
            missingView.ExtraConfiguration["ClinicalWorkspace:Ehis:AccessView"] = "nonexistent_access_view";
            missingView.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedure"] = "sp_list_opemrnotes_nlp";
            missingView.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApproved"] = "true";
            missingView.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApprovalReference"] = "TEST";
            missingView.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureSha256"] = listSha;
            using var c = missingView.AuthorizedClient();
            using var resp = await c.GetAsync($"{QueueUrl}?windowHours=1");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        }

        // 3. Unreachable DB / VPN unavailable -> 503 DATABASE_UNAVAILABLE without leaking host/credentials
        using (var unreachable = clone.Factory(enabled: false))
        {
            unreachable.ExtraConfiguration["ConnectionStrings:HospitalReadOnly"] = "Host=127.0.0.1;Port=1;Database=ehishyd;Username=reader;Password=SuperSecretPassword123;Timeout=1";
            unreachable.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedure"] = "sp_list_opemrnotes_nlp";
            unreachable.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApproved"] = "true";
            unreachable.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApprovalReference"] = "TEST";
            unreachable.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureSha256"] = listSha;
            using var c = unreachable.AuthorizedClient();
            using var resp = await c.GetAsync($"{QueueUrl}?windowHours=1");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
            string body = await resp.Content.ReadAsStringAsync();
            Assert.Contains("DATABASE_UNAVAILABLE", body);
            Assert.DoesNotContain("SuperSecretPassword123", body);

            var health = (await c.GetFromJsonAsync<WorkspaceSourceHealth>(HealthUrl))!;
            Assert.Equal("Unavailable", health.Status);
        }
    }
}
