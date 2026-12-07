using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Apollo.Backend.Clinical;
using Apollo.Backend.Emr;
using Apollo.Backend.Exports;
using Apollo.Backend.Models;
using Apollo.Backend.Storage;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using NpgsqlTypes;

namespace Apollo.Backend.Tests;

/// <summary>
/// Stage 21 isolated synthetic PostgreSQL verification for:
/// A. Supplied V1 hospital procedure (sp_update_opemrnotes_nlp_ai_extraction) contract, multi-row hazard, updateddate drift, and production refusal.
/// B. Proposed exact-note V2 contract (sp_update_opemrnotes_nlp_ai_extraction_v2) across all 19 safety, concurrency, timeout, COMMIT-failure, read-back, schema, and ACL scenarios.
/// C. End-to-end Extract Note -> Foundry (offline fixture) -> Validate -> Apollo Persist -> Hospital Write-Back -> Export reuse (0 extra model/save calls).
/// Strictly isolated to synthetic schemas/roles inside cx_audit_test; zero hospital connections; zero paid Foundry calls.
/// </summary>
public sealed class Stage21ProcedureTests
{
    public const string MandatoryFiveLineNote = """
        MRI LS spine report reviewed.
        Continue physiotherapy and regular back exercises.
        Continue GABAPIN 300 mg twice daily for one month.
        Left S1 root block to be considered if leg pain persists.
        Do not lift weights for three months.
        """;

    public static void AssertSameExtraction(JsonElement left, JsonElement right)
    {
        var a = JsonNode.Parse(left.GetRawText())!;
        var b = JsonNode.Parse(right.GetRawText())!;
        a["exportMetadata"]?.AsObject().Remove("exportedAt");
        b["exportMetadata"]?.AsObject().Remove("exportedAt");
        Assert.True(JsonNode.DeepEquals(a, b), "Expected persisted JSONB and canonical exported JSON to match identically (excluding exportedAt).");
    }

    private static string BuildSuppliedV1ProcedureDdl(string schema) => $$"""
        CREATE OR REPLACE PROCEDURE "{{schema}}".sp_update_opemrnotes_nlp_ai_extraction(
            IN p_opnumber varchar(50),
            IN p_ai_extraction_fields jsonb
        )
        LANGUAGE plpgsql
        AS $$
        DECLARE
            v_rowcount int;
        BEGIN
            UPDATE "{{schema}}".opemrnotes_nlp
            SET
                ai_extraction_fields = p_ai_extraction_fields,
                updateddate = CURRENT_TIMESTAMP
            WHERE opnumber = p_opnumber;

            GET DIAGNOSTICS v_rowcount = ROW_COUNT;

            IF v_rowcount = 0 THEN
                RAISE NOTICE
                    'No rows found in ehis.Opemrnotes_nlp for opnumber = %',
                    p_opnumber;
            ELSE
                RAISE NOTICE
                    '% row(s) updated for opnumber = %',
                    v_rowcount,
                    p_opnumber;
            END IF;
        END;
        $$;
        """;

    private sealed class CountingProcedureSpy(IEhisClinicalExtractionStoredProcedureWriter inner) : IEhisClinicalExtractionStoredProcedureWriter
    {
        public int Calls;
        public Task<(string Status, int Rows)> Execute(NpgsqlConnection connection, NpgsqlTransaction transaction, string schema,
            Guid subject, RecommendationSnapshot note, JsonElement canonical, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return inner.Execute(connection, transaction, schema, subject, note, canonical, ct);
        }
    }

    private sealed class SilentMismatchProcedureStub : IEhisClinicalExtractionStoredProcedureWriter
    {
        public Task<(string Status, int Rows)> Execute(NpgsqlConnection connection, NpgsqlTransaction transaction, string schema,
            Guid subject, RecommendationSnapshot note, JsonElement canonical, CancellationToken ct)
            => Task.FromResult(("Saved", 1)); // Claims Saved=1 without actually updating the row -> read-back MUST reject & roll back!
    }

    // =========================================================================
    // A. Supplied V1 Contract: Signature, Binding, Multi-Row Hazard, updateddate Drift & Refusal
    // =========================================================================

    [PostgresFact]
    public async Task SectionA_SuppliedV1_ContractBinding_MultiRowHazard_UpdatedDateDrift_AndProductionRefusal()
    {
        await using var db = new Stage20Clone();
        await db.Initialize();

        // Install supplied V1 ONLY inside isolated fixture schema (no ALTER OWNER, no GRANT TO PUBLIC).
        await db.Execute(BuildSuppliedV1ProcedureDdl(db.Schema));
        await db.Execute($"""REVOKE ALL ON PROCEDURE "{db.Schema}".sp_update_opemrnotes_nlp_ai_extraction(varchar, jsonb) FROM PUBLIC;""");

        await using var conn = new NpgsqlConnection(db.ApolloConnection);
        await conn.OpenAsync();

        // 1. Verify signature matches the supplied two parameters: (varchar, jsonb)
        await using (var meta = new NpgsqlCommand("""
            SELECT p.prokind = 'p', p.pronargs, p.proargtypes::oid[]
            FROM pg_proc p
            JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = @schema AND p.proname = 'sp_update_opemrnotes_nlp_ai_extraction'
            """, conn))
        {
            meta.Parameters.AddWithValue("schema", db.Schema);
            await using var r = await meta.ExecuteReaderAsync();
            Assert.True(await r.ReadAsync());
            Assert.True(r.GetBoolean(0));
            Assert.Equal(2, r.GetInt16(1));
            var types = (uint[])r.GetValue(2);
            Assert.Equal(2, types.Length);
            Assert.Equal(1043u, types[0]); // varchar
            Assert.Equal(3802u, types[1]); // jsonb
        }

        // Capture initial note 1 & note 2 snapshots (both share SYN-OP-20) and note 3 (SYN-OP-OTHER)
        byte[] msg1Before = await db.MessageBytes("1");
        byte[] msg2Before = await db.MessageBytes("2");
        using var readFactory = db.Factory(enabled: false);
        using var readClient = readFactory.AuthorizedClient();
        await WorkspaceFactory.Csrf(readClient);
        var note1Before = await Stage20Clone.Load(readClient, "1", "SYN-OP-20", "SYN-UHID-20");
        var note2Before = await Stage20Clone.Load(readClient, "2", "SYN-OP-20", "SYN-UHID-20");
        Guid execIdBefore = ClinicalWorkspaceEndpoints.ExecutionId(note1Before);

        var notices = new List<string>();
        conn.Notice += (_, e) => notices.Add(e.Notice.MessageText);

        // 2 & 6. Nonexistent OP updates 0 rows and emits NOTICE with no result set
        var payloadObj = new { schemaVersion = "apollo.clinical-extraction.export.v1", source = new { opNoteId = "1", opNumber = "SYN-OP-20" }, testMarker = "note-1-only" };
        string payloadJson = JsonSerializer.Serialize(payloadObj);

        await using (var missingCall = new NpgsqlCommand($"CALL \"{db.Schema}\".sp_update_opemrnotes_nlp_ai_extraction(@p_opnumber, @p_ai_extraction_fields)", conn))
        {
            missingCall.Parameters.Add(new NpgsqlParameter("p_opnumber", NpgsqlDbType.Varchar, 50) { Value = "SYN-OP-NONEXISTENT" });
            missingCall.Parameters.Add(new NpgsqlParameter("p_ai_extraction_fields", NpgsqlDbType.Jsonb) { Value = payloadJson });
            await using var reader = await missingCall.ExecuteReaderAsync();
            Assert.Equal(0, reader.FieldCount); // V1 returns no result set / commit receipt
            Assert.False(await reader.ReadAsync());
        }
        Assert.Contains(notices, n => n.Contains("No rows found", StringComparison.OrdinalIgnoreCase));
        Assert.Null(await db.Json("1"));
        Assert.Null(await db.Json("2"));
        Assert.Null(await db.Json("3"));

        // 3, 4, 5, 7, 8. Execute V1 on SYN-OP-20: proves varchar/jsonb binding works, real jsonb object stored,
        // updateddate is mutated, AND BOTH note 1 AND note 2 are overwritten!
        notices.Clear();
        await using (var multiCall = new NpgsqlCommand($"CALL \"{db.Schema}\".sp_update_opemrnotes_nlp_ai_extraction(@p_opnumber, @p_ai_extraction_fields)", conn))
        {
            multiCall.Parameters.Add(new NpgsqlParameter("p_opnumber", NpgsqlDbType.Varchar, 50) { Value = "SYN-OP-20" });
            multiCall.Parameters.Add(new NpgsqlParameter("p_ai_extraction_fields", NpgsqlDbType.Jsonb) { Value = payloadJson });
            await using var reader = await multiCall.ExecuteReaderAsync();
            Assert.Equal(0, reader.FieldCount); // Notices are NOT reliable commit receipts
        }
        Assert.Contains(notices, n => n.Contains("2 row(s) updated", StringComparison.OrdinalIgnoreCase));

        // Verify stored column is genuine JSONB object (not JSON-encoded string)
        await using (var typeCheck = new NpgsqlCommand($"SELECT jsonb_typeof(ai_extraction_fields) FROM \"{db.Schema}\".opemrnotes_nlp WHERE id = '1'", conn))
        {
            Assert.Equal("object", (string)(await typeCheck.ExecuteScalarAsync())!);
        }

        // CRITICAL MULTI-ROW HAZARD PROOF: note 2 was overwritten with note 1's JSON!
        var stored1 = await db.Json("1");
        var stored2 = await db.Json("2");
        Assert.NotNull(stored1);
        Assert.NotNull(stored2);
        Assert.Equal("1", stored1!.Value.GetProperty("source").GetProperty("opNoteId").GetString());
        Assert.Equal("1", stored2!.Value.GetProperty("source").GetProperty("opNoteId").GetString()); // Note 2 corrupted with Note 1's payload!
        Assert.Null(await db.Json("3")); // Different OP unaffected

        // V1 mutates updateddate on both notes. Content identity stays stable for unchanged messages.
        var note1After = await Stage20Clone.Load(readClient, "1", "SYN-OP-20", "SYN-UHID-20");
        var note2After = await Stage20Clone.Load(readClient, "2", "SYN-OP-20", "SYN-UHID-20");
        Assert.NotEqual(note1Before.SourceUpdatedAt, note1After.SourceUpdatedAt);
        Assert.NotEqual(note2Before.SourceUpdatedAt, note2After.SourceUpdatedAt);
        Assert.Equal(note1Before.SourceVersion, note1After.SourceVersion);
        Assert.Equal(execIdBefore, ClinicalWorkspaceEndpoints.ExecutionId(note1After)); // Timestamp-only updates must not cause paid re-inference.
        Assert.Equal(msg1Before, await db.MessageBytes("1"));
        Assert.Equal(msg2Before, await db.MessageBytes("2"));

        // 9. Production exact-note mode unconditionally refuses the unsafe V1 contract even if Enabled=true and SHA-256 is populated
        await using var v1RefusalConfigFactory = db.Factory(enabled: true);
        var cfg = v1RefusalConfigFactory.Services.GetRequiredService<IConfiguration>();
        cfg["ClinicalWorkspace:WriteBack:Procedure"] = EhisClinicalExtractionStoredProcedureWriter.SuppliedV1Name;
        var caps = ClinicalExtractionWriteBackService.Capabilities(cfg);
        Assert.False(caps.SuppliedV1ExactNoteSafe);
        Assert.False(caps.SuppliedV1ProductionEligible);
        Assert.False(caps.SafeWriteBackEligible);
        Assert.False(ClinicalExtractionWriteBackService.Enabled(cfg));
        Assert.Contains(EhisClinicalExtractionStoredProcedureWriter.Name, caps.BlockReason!, StringComparison.Ordinal);

        using var client = v1RefusalConfigFactory.AuthorizedClient();
        await WorkspaceFactory.Csrf(client);
        v1RefusalConfigFactory.Azure.CandidateOverride = Stage19ExportTests.Candidate();
        using var extractResp = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(await Stage20Clone.Load(client)));
        extractResp.EnsureSuccessStatusCode();
        var workspaceResult = (await extractResp.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("Disabled", workspaceResult.HospitalSave!.Status);
        Assert.False(workspaceResult.HospitalSave.Committed);
        Assert.Contains("affects all rows for this OP number", workspaceResult.HospitalSave.Detail, StringComparison.OrdinalIgnoreCase);
    }

    // =========================================================================
    // B. Proposed Safe V2 Contract: Exhaustive Safety, Concurrency, Timeout,
    //    COMMIT Failure, Read-Back Mismatch, Schema Failure, ACL & Partial Review
    // =========================================================================

    [PostgresFact]
    public async Task SectionB_ProposedV2_SingleAndMultiNote_IdentityRejection_AndStaleGuards()
    {
        await using var db = new Stage20Clone();
        await db.Initialize();
        using var f = db.Factory(enabled: true);
        using var c = f.AuthorizedClient();
        await WorkspaceFactory.Csrf(c);

        // 1. One OP with one note (SYN-OP-OTHER, id='3')
        var note3 = await Stage20Clone.Load(c, "3", "SYN-OP-OTHER", "SYN-UHID-OTHER");
        byte[] msg3Before = await db.MessageBytes("3");
        f.Azure.CandidateOverride = Stage19ExportTests.Candidate();
        using var ext3 = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note3));
        ext3.EnsureSuccessStatusCode();
        var res3 = (await ext3.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("Saved", res3.HospitalSave!.Status);
        Assert.True(res3.HospitalSave.Committed);
        Assert.NotNull(await db.Json("3"));
        Assert.Null(await db.Json("1"));
        Assert.Null(await db.Json("2"));
        Assert.Equal(msg3Before, await db.MessageBytes("3"));
        Assert.Equal(note3.SourceVersion, (await Stage20Clone.Load(c, "3", "SYN-OP-OTHER", "SYN-UHID-OTHER")).SourceVersion); // updateddate preserved!

        // 2. Direct V2 service-level checks for wrong note ID, wrong OP, wrong UHID, unauthorized clinician, stale text, stale timestamp
        var writer = f.Services.GetRequiredService<IClinicalExtractionWriteBackService>();
        var sourceReader = f.Services.GetRequiredService<IRecommendationSource>();
        var repo = f.Services.GetRequiredService<IExtractionRepository>();
        var note1Http = await Stage20Clone.Load(c, "1", "SYN-OP-20", "SYN-UHID-20");
        var note1 = (await sourceReader.Load(SyntheticRecommendations.Subject, "SYN-UHID-20", "SYN-OP-20", "1", CancellationToken.None))!;
        byte[] msg1Before = await db.MessageBytes("1");
        byte[] msg2Before = await db.MessageBytes("2");

        // Extract note 1 cleanly -> updates ONLY note 1 (note 2 stays NULL)
        using var ext1 = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note1Http));
        ext1.EnsureSuccessStatusCode();
        var res1 = (await ext1.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("Saved", res1.HospitalSave!.Status);
        Assert.NotNull(await db.Json("1"));
        Assert.Null(await db.Json("2"));
        Assert.Equal(msg1Before, await db.MessageBytes("1"));
        Assert.Equal(msg2Before, await db.MessageBytes("2"));

        var savedExport = (await repo.GetPersistedExportAsync(res1.ExtractionId.ToString("D")))!;
        var canonical1 = ClinicalExportProjection.Build(savedExport, note1.Recommendations, DateTimeOffset.UtcNow);

        // Wrong note ID / wrong OP / wrong UHID / unauthorized clinician
        var wrongNote = await writer.Save(SyntheticRecommendations.Subject, note1 with { OpNoteId = "999" }, canonical1, CancellationToken.None);
        Assert.Equal("InvalidExtraction", wrongNote.Receipt.Status); // Identity mismatch caught before DB touch!
        var wrongOp = await writer.Save(SyntheticRecommendations.Subject, note1 with { OpNumber = "SYN-OP-OTHER" }, canonical1, CancellationToken.None);
        Assert.Equal("InvalidExtraction", wrongOp.Receipt.Status);
        var wrongUhid = await writer.Save(SyntheticRecommendations.Subject, note1 with { Uhid = "SYN-UHID-OTHER" }, canonical1, CancellationToken.None);
        Assert.Equal("InvalidExtraction", wrongUhid.Receipt.Status);
        var unauthDoctor = await writer.Save(Guid.NewGuid(), note1, canonical1, CancellationToken.None);
        Assert.Equal("Unauthorized", unauthDoctor.Receipt.Status);
        Assert.False(unauthDoctor.Receipt.Committed);

        // Source update during extraction (message changed after load, before write-back)
        await db.Execute($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET message = message || E'\\nEdited mid-extraction.' WHERE id = '1'");
        var staleText = await writer.Save(SyntheticRecommendations.Subject, note1, canonical1, CancellationToken.None);
        Assert.Equal("SourceChanged", staleText.Receipt.Status);
        Assert.False(staleText.Receipt.Committed);

        // Stale timestamp only (bump updateddate on note 2 after loading)
        var note2Http = await Stage20Clone.Load(c, "2", "SYN-OP-20", "SYN-UHID-20");
        var note2 = (await sourceReader.Load(SyntheticRecommendations.Subject, "SYN-UHID-20", "SYN-OP-20", "2", CancellationToken.None))!;
        using var ext2Pre = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note2Http));
        ext2Pre.EnsureSuccessStatusCode();
        var res2Pre = (await ext2Pre.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        var saved2 = (await repo.GetPersistedExportAsync(res2Pre.ExtractionId.ToString("D")))!;
        var canonical2 = ClinicalExportProjection.Build(saved2, note2.Recommendations, DateTimeOffset.UtcNow);
        await db.Execute($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET updateddate = updateddate + interval '5 seconds', ai_extraction_fields = NULL WHERE id = '2'");
        var staleTimestamp = await writer.Save(SyntheticRecommendations.Subject, note2, canonical2, CancellationToken.None);
        Assert.Equal("SourceChanged", staleTimestamp.Receipt.Status);
        Assert.Null(await db.Json("2"));
    }

    [PostgresFact]
    public async Task SectionB_ProposedV2_CommitException_LockTimeout_ReadBackMismatch_SchemaFailure_AndPartialPolicy()
    {
        await using var db = new Stage20Clone();
        await db.Initialize();
        using var f = db.Factory(enabled: true);
        using var c = f.AuthorizedClient();
        await WorkspaceFactory.Csrf(c);
        var sourceReader = f.Services.GetRequiredService<IRecommendationSource>();
        var noteHttp = await Stage20Clone.Load(c, "1", "SYN-OP-20", "SYN-UHID-20");
        var note = (await sourceReader.Load(SyntheticRecommendations.Subject, "SYN-UHID-20", "SYN-OP-20", "1", CancellationToken.None))!;
        byte[] msgBefore = await db.MessageBytes("1");

        // Prepare persisted Apollo extraction with write-back disabled first so we can inject exact write-back faults cleanly
        var cfg = f.Services.GetRequiredService<IConfiguration>();
        cfg["ClinicalWorkspace:WriteBack:Enabled"] = "false";
        f.Azure.CandidateOverride = Stage19ExportTests.Candidate();
        using var ext = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(noteHttp));
        ext.EnsureSuccessStatusCode();
        var res = (await ext.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("Disabled", res.HospitalSave!.Status);
        Assert.Null(await db.Json("1"));

        var repo = f.Services.GetRequiredService<IExtractionRepository>();
        var saved = (await repo.GetPersistedExportAsync(res.ExtractionId.ToString("D")))!;
        var canonical = ClinicalExportProjection.Build(saved, note.Recommendations, DateTimeOffset.UtcNow);
        cfg["ClinicalWorkspace:WriteBack:Enabled"] = "true";
        var writer = f.Services.GetRequiredService<IClinicalExtractionWriteBackService>();

        // 1. Partially verified clinical data blocked when AllowPartiallyVerified = false -> ReviewRequired
        cfg["ClinicalWorkspace:WriteBack:AllowPartiallyVerified"] = "false";
        var partialDoc = canonical with { Extraction = canonical.Extraction with { VerificationStatus = "partially_verified" } };
        var partialOutcome = await writer.Save(SyntheticRecommendations.Subject, note, partialDoc, CancellationToken.None);
        Assert.Equal("ReviewRequired", partialOutcome.Receipt.Status);
        Assert.False(partialOutcome.Receipt.Committed);
        Assert.Null(await db.Json("1"));
        cfg["ClinicalWorkspace:WriteBack:AllowPartiallyVerified"] = "true";

        // 2. JSON schema failure -> InvalidExtraction without touching DB
        var badSchemaDoc = canonical with { SchemaVersion = "invalid.schema.v999" };
        var schemaOutcome = await writer.Save(SyntheticRecommendations.Subject, note, badSchemaDoc, CancellationToken.None);
        Assert.Equal("InvalidExtraction", schemaOutcome.Receipt.Status);
        Assert.False(schemaOutcome.Receipt.Committed);
        Assert.Null(await db.Json("1"));

        // 3. Read-back mismatch (procedure claims Saved=1 without updating row) -> SaveConflict & rollback
        var mismatchWriter = new ClinicalExtractionWriteBackService(cfg, new SilentMismatchProcedureStub());
        var mismatchOutcome = await mismatchWriter.Save(SyntheticRecommendations.Subject, note, canonical, CancellationToken.None);
        Assert.Equal("SaveConflict", mismatchOutcome.Receipt.Status);
        Assert.False(mismatchOutcome.Receipt.Committed);
        Assert.Null(await db.Json("1"));

        // 4. Database lock timeout (another session holds FOR UPDATE lock on row 1 beyond 3s lock_timeout)
        await using (var blockerConn = new NpgsqlConnection(db.ApolloConnection))
        {
            await blockerConn.OpenAsync();
            await using var blockerTx = await blockerConn.BeginTransactionAsync();
            await using (var lockCmd = new NpgsqlCommand($"SELECT 1 FROM \"{db.Schema}\".opemrnotes_nlp WHERE id = '1' FOR UPDATE", blockerConn, blockerTx))
                await lockCmd.ExecuteScalarAsync();

            var timeoutOutcome = await writer.Save(SyntheticRecommendations.Subject, note, canonical, CancellationToken.None);
            Assert.Equal("DatabaseUnavailable", timeoutOutcome.Receipt.Status);
            Assert.False(timeoutOutcome.Receipt.Committed);
            await blockerTx.RollbackAsync();
        }
        Assert.Null(await db.Json("1"));

        // 5. Exception at COMMIT (DEFERRABLE INITIALLY DEFERRED constraint trigger fires strictly during COMMIT!)
        await db.Execute($$"""
            CREATE FUNCTION "{{db.Schema}}".fail_at_commit() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'Simulated COMMIT-time persistence failure';
            END $$;
            CREATE CONSTRAINT TRIGGER commit_fault
                AFTER UPDATE ON "{{db.Schema}}".opemrnotes_nlp
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW EXECUTE FUNCTION "{{db.Schema}}".fail_at_commit();
            """);

        var commitFailOutcome = await writer.Save(SyntheticRecommendations.Subject, note, canonical, CancellationToken.None);
        Assert.Equal("DatabaseUnavailable", commitFailOutcome.Receipt.Status);
        Assert.Null(commitFailOutcome.Receipt.Committed); // Uncertain COMMIT handled safely (committed == null)!
        Assert.Null(await db.Json("1")); // Confirmed rolled back
        Assert.Equal(msgBefore, await db.MessageBytes("1"));
    }

    [PostgresFact]
    public async Task SectionB_ProposedV2_ProcedureSecurityPreflight_RejectsPublicGrant_SecurityDefiner_WrongSha_AndOverloads()
    {
        await using var db = new Stage20Clone();
        await db.Initialize();
        using var f = db.Factory(enabled: true);
        using var c = f.AuthorizedClient();
        await WorkspaceFactory.Csrf(c);
        var sourceReader = f.Services.GetRequiredService<IRecommendationSource>();
        var noteHttp = await Stage20Clone.Load(c, "1", "SYN-OP-20", "SYN-UHID-20");
        var note = (await sourceReader.Load(SyntheticRecommendations.Subject, "SYN-UHID-20", "SYN-OP-20", "1", CancellationToken.None))!;

        var cfg = f.Services.GetRequiredService<IConfiguration>();
        string validSha = cfg["ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256"]!;

        // 1. Tampered SHA-256 fails closed
        cfg["ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256"] = new string('0', 64);
        f.Azure.CandidateOverride = Stage19ExportTests.Candidate();
        using var ext = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(noteHttp));
        ext.EnsureSuccessStatusCode();
        var r1 = (await ext.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("DatabaseUnavailable", r1.HospitalSave!.Status);
        Assert.Null(await db.Json("1"));

        // Restore valid SHA, then grant EXECUTE TO PUBLIC -> MUST fail closed!
        cfg["ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256"] = validSha;
        await db.Execute($"""GRANT EXECUTE ON PROCEDURE "{db.Schema}".sp_update_opemrnotes_nlp_ai_extraction_v2 TO PUBLIC;""");
        var repo = f.Services.GetRequiredService<IExtractionRepository>();
        var saved = (await repo.GetPersistedExportAsync(r1.ExtractionId.ToString("D")))!;
        var canonical = ClinicalExportProjection.Build(saved, note.Recommendations, DateTimeOffset.UtcNow);
        var writer = f.Services.GetRequiredService<IClinicalExtractionWriteBackService>();
        var publicOutcome = await writer.Save(SyntheticRecommendations.Subject, note, canonical, CancellationToken.None);
        Assert.Equal("DatabaseUnavailable", publicOutcome.Receipt.Status);
        Assert.Null(await db.Json("1"));

        // Revoke PUBLIC; an unapproved SECURITY DEFINER owned by the runtime LOGIN must fail closed.
        // V0014 deliberately permits only the separately pinned NOLOGIN/non-owner definer.
        await db.Execute($"""REVOKE ALL ON PROCEDURE "{db.Schema}".sp_update_opemrnotes_nlp_ai_extraction_v2 FROM PUBLIC;""");
        await db.Execute($"""ALTER PROCEDURE "{db.Schema}".sp_update_opemrnotes_nlp_ai_extraction_v2 OWNER TO "{db.Role}";""");
        var secDefOutcome = await writer.Save(SyntheticRecommendations.Subject, note, canonical, CancellationToken.None);
        Assert.Equal("DatabaseUnavailable", secDefOutcome.Receipt.Status);
        Assert.Null(await db.Json("1"));

        // Restore the approved definer owner; an overloaded procedure must still fail closed.
        await db.Execute($"""ALTER PROCEDURE "{db.Schema}".sp_update_opemrnotes_nlp_ai_extraction_v2 OWNER TO "{db.WriterRole}";""");
        await db.Execute($$"""CREATE PROCEDURE "{{db.Schema}}".sp_update_opemrnotes_nlp_ai_extraction_v2(IN x text) LANGUAGE plpgsql AS $$ BEGIN END $$;""");
        var overloadOutcome = await writer.Save(SyntheticRecommendations.Subject, note, canonical, CancellationToken.None);
        Assert.Equal("DatabaseUnavailable", overloadOutcome.Receipt.Status);
        Assert.Null(await db.Json("1"));
    }

    // =========================================================================
    // C. End-to-End 5-Line Mandatory Clinical Note: 6 Grounded Facts, Trigger
    //    Timing, Zero Extra Calls on Exports, and Partial-Failure Preservation
    // =========================================================================

    [PostgresFact]
    public async Task SectionC_EndToEnd_MandatoryFiveLineNote_SavesAtExtractCompletion_AndExportsMakeZeroModelOrSaveCalls()
    {
        await using var db = new Stage20Clone();
        await db.Initialize();
        await using (var conn = new NpgsqlConnection(db.ApolloConnection))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET message = @note WHERE id = '1'", conn);
            cmd.Parameters.AddWithValue("note", MandatoryFiveLineNote);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }

        CountingProcedureSpy? spy = null;
        using var baseFactory = db.Factory(enabled: true);
        using var factory = baseFactory.WithWebHostBuilder(b => b.ConfigureServices(services =>
        {
            services.RemoveAll<IEhisClinicalExtractionStoredProcedureWriter>();
            services.AddSingleton<IEhisClinicalExtractionStoredProcedureWriter>(sp =>
            {
                spy = new CountingProcedureSpy(new EhisClinicalExtractionStoredProcedureWriter(sp.GetRequiredService<IConfiguration>()));
                return spy;
            });
        }));

        baseFactory.Azure.CandidateOverride = Stage19ExportTests.Candidate();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Subject", SyntheticRecommendations.Subject.ToString());
        await WorkspaceFactory.Csrf(client);

        var source = await Stage20Clone.Load(client, "1", "SYN-OP-20", "SYN-UHID-20");
        Assert.Equal(MandatoryFiveLineNote, source.Recommendations);
        byte[] msgBefore = await db.MessageBytes("1");

        // Step 1: Extract Note -> triggers Foundry (1 call), validation, Apollo persistence, AND hospital V2 save (1 call)
        using var extractResp = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(source));
        extractResp.EnsureSuccessStatusCode();
        var workspace = (await extractResp.Content.ReadFromJsonAsync<WorkspaceResult>())!;

        Assert.NotNull(workspace.Extraction);
        Assert.True(workspace.Extraction!.Saved);
        Assert.Equal("Saved", workspace.HospitalSave!.Status);
        Assert.True(workspace.HospitalSave.Committed);
        Assert.Equal(1, baseFactory.Azure.Calls);
        Assert.NotNull(spy);
        Assert.Equal(1, spy!.Calls);
        Assert.Equal(msgBefore, await db.MessageBytes("1"));
        Assert.Null(await db.Json("2")); // Sibling note under same OP untouched!

        // Step 2: Download compact JSON, full audit JSON, FHIR, and CSV -> MUST reuse persisted Apollo extraction with 0 Foundry calls & 0 procedure calls!
        string id = workspace.ExtractionId.ToString("D");
        JsonElement? downloadedCompact = null;
        JsonElement? downloadedJson = null;
        foreach (string format in new[] { "json", "audit-json", "fhir", "csv" })
        {
            using var exp = await client.GetAsync(Stage19ExportTests.Url(source, id, format));
            Assert.True(exp.IsSuccessStatusCode, $"Export {format} failed: {await exp.Content.ReadAsStringAsync()}");
            string body = await exp.Content.ReadAsStringAsync();
            Assert.False(string.IsNullOrWhiteSpace(body));
            if (format == "json")
            {
                downloadedCompact = JsonSerializer.Deserialize<JsonElement>(body);
                Assert.Equal("apollo.clinical.compact.v1", downloadedCompact.Value.GetProperty("schemaVersion").GetString());
                Assert.DoesNotContain("\"_\"", body); // Never write UI '_' placeholders into compact JSON!
            }
            if (format == "audit-json")
            {
                downloadedJson = JsonSerializer.Deserialize<JsonElement>(body);
                Assert.DoesNotContain("\"_\"", body); // Never write UI '_' placeholders into canonical audit JSON!
            }
        }
        Assert.NotNull(downloadedCompact);

        Assert.Equal(1, baseFactory.Azure.Calls); // ZERO extra Foundry calls!
        Assert.Equal(1, spy.Calls);               // ZERO extra write-back calls!

        // Step 3: Validate all 6 clinical facts & category counts (1, 1, 0, 3, 1)
        var doc = downloadedJson!.Value;
        AssertSameExtraction(doc, (await db.Json("1"))!.Value);
        Assert.Equal("apollo.clinical-extraction.export.v1", doc.GetProperty("schemaVersion").GetString());
        Assert.Equal(1, doc.GetProperty("medications").GetArrayLength());
        Assert.Equal(1, doc.GetProperty("investigations").GetArrayLength());
        Assert.Equal(0, doc.GetProperty("followUps").GetArrayLength());
        Assert.Equal(3, doc.GetProperty("careAdvice").GetArrayLength());
        Assert.Equal(1, doc.GetProperty("otherRecommendations").GetArrayLength());

        var med = doc.GetProperty("medications")[0];
        Assert.Contains("GABAPIN", med.GetProperty("name").GetString()!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("300 mg", med.GetProperty("strength").GetProperty("sourceText").GetString());
        Assert.Equal(300m, med.GetProperty("strength").GetProperty("value").GetDecimal());
        Assert.Equal("mg", med.GetProperty("strength").GetProperty("unit").GetString());
        Assert.Equal(JsonValueKind.Null, med.GetProperty("route").ValueKind); // Never fabricate missing route
        Assert.Equal(JsonValueKind.Null, med.GetProperty("dose").ValueKind);  // Strength kept separate from dose
        Assert.Equal("one month", med.GetProperty("duration").GetProperty("text").GetString());

        var inv = doc.GetProperty("investigations")[0];
        Assert.Equal("report_reviewed", inv.GetProperty("orderIntent").GetString());
        Assert.Equal(JsonValueKind.Null, inv.GetProperty("result").ValueKind);

        var other = doc.GetProperty("otherRecommendations")[0];
        Assert.Equal("under_consideration", other.GetProperty("procedureIntent").GetString());
        Assert.Equal("if leg pain persists", other.GetProperty("condition").GetString());

        // Step 4: Partial failure behavior — if hospital DB fails on a second note, Apollo extraction & downloads STILL succeed!
        var source2 = await Stage20Clone.Load(client, "2", "SYN-OP-20", "SYN-UHID-20");
        factory.Services.GetRequiredService<IConfiguration>()["ConnectionStrings:HospitalWriteBack"] = "Host=127.0.0.1;Port=1;Database=offline;Username=offline;Timeout=1";
        using var ext2 = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(source2));
        ext2.EnsureSuccessStatusCode();
        var res2 = (await ext2.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.NotNull(res2.Extraction);
        Assert.True(res2.Extraction!.Saved);
        Assert.Equal("DatabaseUnavailable", res2.HospitalSave!.Status);
        Assert.False(res2.HospitalSave.Committed == true);
        Assert.True(res2.ExportAllowed);
        using var dl2 = await client.GetAsync(Stage19ExportTests.Url(source2, res2.ExtractionId.ToString("D"), "json"));
        Assert.True(dl2.IsSuccessStatusCode);
        Assert.Equal(2, baseFactory.Azure.Calls); // No automatic retry of paid inference!
    }
}
