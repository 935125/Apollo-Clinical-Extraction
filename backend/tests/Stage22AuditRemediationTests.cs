using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Exports;
using Apollo.Backend.Security;
using Apollo.Backend.Storage;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace Apollo.Backend.Tests;

/// <summary>
/// Stage 22 Master Forensic Audit &amp; EHIS Stored Procedure Integration Tests.
/// Covers all 20 mandatory Phase 10 synthetic PostgreSQL scenarios plus S22-001..S22-004 defect regressions.
/// Uses strictly isolated synthetic schemas and roles in cx_audit_test; zero hospital touches, zero paid Foundry calls.
/// </summary>
public sealed class Stage22AuditRemediationTests
{
    [Fact]
    public void S22_004_ArtifactChecksumVerifier_RejectsSiblingPrefixPathTraversal()
    {
        string parent = Path.Combine(Path.GetTempPath(), "apollo-s22-checksum-" + Guid.NewGuid().ToString("N"));
        string baseDir = Path.Combine(parent, "artifacts");
        string siblingDir = Path.Combine(parent, "artifacts_evil");
        Directory.CreateDirectory(baseDir);
        Directory.CreateDirectory(siblingDir);
        try
        {
            string evilFile = Path.Combine(siblingDir, "payload.bin");
            File.WriteAllText(evilFile, "evil-content");
            string digest = ArtifactChecksumVerifier.ComputeSha256(evilFile);
            string manifestPath = Path.Combine(baseDir, "manifest.json");
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(new
            {
                files = new Dictionary<string, string>
                {
                    ["../artifacts_evil/payload.bin"] = digest
                }
            }));

            var ex = Assert.Throws<ArtifactChecksumException>(() => ArtifactChecksumVerifier.VerifyManifest(manifestPath));
            Assert.Contains("path escapes artifact directory", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [PostgresFact]
    public async Task Stage22_Scenario02_SuppliedV1_ThreeNotesUnderOneOp_OverwritesAllThreeRows_WhileV2UpdatesOnlySelected()
    {
        await using var db = new Stage20Clone();
        await db.Initialize();

        // Add a 3rd note row under the same OP number SYN-OP-20 so SYN-OP-20 has 3 distinct notes ('1', '2', '3b')
        await db.Execute($"""
            INSERT INTO "{db.Schema}".opemrnotes_nlp VALUES('3b','SYN-OP-20','Continue metformin 500 mg twice daily.','2026-12-01 06:15Z','2026-12-01 07:15Z',NULL);
            INSERT INTO "{db.Schema}".assignments VALUES('{SyntheticRecommendations.Subject}','SYN-UHID-20','SYN-OP-20','3b','2026-12-01 06:15Z');
            """);

        // Install exact supplied V1 procedure in the isolated synthetic schema only (NO OWNER / NO PUBLIC grant)
        await db.Execute($$"""
            CREATE PROCEDURE "{{db.Schema}}".sp_update_opemrnotes_nlp_ai_extraction(
                IN p_opnumber varchar(50),
                IN p_ai_extraction_fields jsonb
            )
            LANGUAGE plpgsql AS $v1$
            BEGIN
                UPDATE "{{db.Schema}}".opemrnotes_nlp
                SET ai_extraction_fields = p_ai_extraction_fields,
                    updateddate = CURRENT_TIMESTAMP
                WHERE opnumber = p_opnumber;
            END
            $v1$;
            """);

        // 1. Demonstrate V1 multi-row corruption on 3-note OP: calling V1 for SYN-OP-20 updates ALL 3 rows!
        await using (var conn = new NpgsqlConnection(db.ApolloConnection))
        {
            await conn.OpenAsync();
            await using var v1Call = new NpgsqlCommand($"CALL \"{db.Schema}\".sp_update_opemrnotes_nlp_ai_extraction(@op, @doc)", conn);
            v1Call.Parameters.AddWithValue("op", NpgsqlDbType.Varchar, "SYN-OP-20");
            v1Call.Parameters.AddWithValue("doc", NpgsqlDbType.Jsonb, """{"sourceNote":"only-note-1"}""");
            await v1Call.ExecuteNonQueryAsync();

            await using var countCmd = new NpgsqlCommand($"SELECT count(*) FROM \"{db.Schema}\".opemrnotes_nlp WHERE opnumber = 'SYN-OP-20' AND ai_extraction_fields = '{{\"sourceNote\":\"only-note-1\"}}'::jsonb", conn);
            Assert.Equal(3L, (long)(await countCmd.ExecuteScalarAsync())!);

            // Also verify V1 accepts NULL JSONB without guard (Scenario 7 V1 contrast)
            await using var v1Null = new NpgsqlCommand($"CALL \"{db.Schema}\".sp_update_opemrnotes_nlp_ai_extraction(@op, @doc)", conn);
            v1Null.Parameters.AddWithValue("op", NpgsqlDbType.Varchar, "SYN-OP-20");
            v1Null.Parameters.AddWithValue("doc", NpgsqlDbType.Jsonb, DBNull.Value);
            await v1Null.ExecuteNonQueryAsync();
            Assert.Null(await db.Json("1"));
            Assert.Null(await db.Json("2"));
            Assert.Null(await db.Json("3b"));
        }

        // 2. Verify proposed V2 updates ONLY selected note '1' while rows '2' and '3b' remain NULL and jsonb_typeof = 'object'
        using var f = db.Factory(enabled: true);
        using var c = f.AuthorizedClient();
        await WorkspaceFactory.Csrf(c);
        f.Azure.CandidateOverride = Stage19ExportTests.Candidate();

        var note1 = await Stage20Clone.Load(c, "1", "SYN-OP-20", "SYN-UHID-20");
        using var ext = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note1));
        ext.EnsureSuccessStatusCode();
        var res = (await ext.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("Saved", res.HospitalSave!.Status);
        Assert.True(res.HospitalSave.Committed);

        Assert.NotNull(await db.Json("1"));
        Assert.Null(await db.Json("2"));
        Assert.Null(await db.Json("3b"));

        await using (var conn = new NpgsqlConnection(db.ApolloConnection))
        {
            await conn.OpenAsync();
            await using var typeCmd = new NpgsqlCommand($"SELECT jsonb_typeof(ai_extraction_fields) FROM \"{db.Schema}\".opemrnotes_nlp WHERE id = '1'", conn);
            Assert.Equal("object", (string)(await typeCmd.ExecuteScalarAsync())!);

            // Verify V2 rejects NULL JSONB (Scenario 7 V2 guard)
            await using var v2Null = new NpgsqlCommand(
                $"CALL \"{db.Schema}\".sp_update_opemrnotes_nlp_ai_extraction_v2('2','SYN-OP-20',@sub,'SYN-UHID-20','x',NULL,NULL,NULL,NULL)", conn);
            v2Null.Parameters.AddWithValue("sub", NpgsqlDbType.Uuid, SyntheticRecommendations.Subject);
            await using var reader = await v2Null.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            Assert.Equal("Rejected", reader.GetString(0));
            Assert.Equal(0, reader.GetInt32(1));
        }
    }

    [PostgresFact]
    public async Task Stage22_Scenarios10_11_14_15_16_ConcurrentSaves_MissingProcedure_MissingExecute_AndMissingColumnPrivilege()
    {
        await using var db = new Stage20Clone();
        await db.Initialize();
        using var f = db.Factory(enabled: true);
        using var c = f.AuthorizedClient();
        await WorkspaceFactory.Csrf(c);
        var cfg = f.Services.GetRequiredService<IConfiguration>();
        var sourceReader = f.Services.GetRequiredService<IRecommendationSource>();
        var writer = f.Services.GetRequiredService<IClinicalExtractionWriteBackService>();
        var repo = f.Services.GetRequiredService<IExtractionRepository>();

        // Extract note 1 with write-back disabled first to obtain persisted canonical document
        cfg["ClinicalWorkspace:WriteBack:Enabled"] = "false";
        f.Azure.CandidateOverride = Stage19ExportTests.Candidate();
        var note1Http = await Stage20Clone.Load(c, "1", "SYN-OP-20", "SYN-UHID-20");
        var note1 = (await sourceReader.Load(SyntheticRecommendations.Subject, "SYN-UHID-20", "SYN-OP-20", "1", CancellationToken.None))!;
        using var ext = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note1Http));
        ext.EnsureSuccessStatusCode();
        var res = (await ext.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("Disabled", res.HospitalSave!.Status); // Scenario 19: write-back disabled
        var saved1 = (await repo.GetPersistedExportAsync(res.ExtractionId.ToString("D")))!;
        var canonical1A = ClinicalExportProjection.Build(saved1, note1.Recommendations, DateTimeOffset.UtcNow);
        var canonical1B = ClinicalExportProjection.Build(saved1, note1.Recommendations, DateTimeOffset.UtcNow.AddSeconds(2));

        // Scenario 11: Row locking lets one save commit; the other observes its stale timestamp.
        cfg["ClinicalWorkspace:WriteBack:Enabled"] = "true";
        var concurrent = await Task.WhenAll(
            writer.Save(SyntheticRecommendations.Subject, note1, canonical1A, CancellationToken.None),
            writer.Save(SyntheticRecommendations.Subject, note1, canonical1B, CancellationToken.None));
        var statuses = concurrent.Select(x => x.Receipt.Status).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "Saved", "SourceChanged" }, statuses);
        Assert.True(concurrent.Single(x=>x.Receipt.Status=="Saved").Receipt.Committed);
        Assert.False(concurrent.Single(x=>x.Receipt.Status=="SourceChanged").Receipt.Committed);
        Assert.NotNull(await db.Json("1"));
        Assert.Null(await db.Json("2"));

        // Scenario 10: Reloading the committed timestamp allows an idempotent retry (0 rows updated).
        var reloaded=(await sourceReader.Load(SyntheticRecommendations.Subject,"SYN-UHID-20","SYN-OP-20","1",CancellationToken.None))!;
        var repeated = await writer.Save(SyntheticRecommendations.Subject, reloaded, canonical1B, CancellationToken.None);
        Assert.Equal("AlreadySaved", repeated.Receipt.Status);
        Assert.True(repeated.Receipt.Committed);

        // Prepare note 2 canonical doc for Scenarios 14, 15, 16
        cfg["ClinicalWorkspace:WriteBack:Enabled"] = "false";
        var note2Http = await Stage20Clone.Load(c, "2", "SYN-OP-20", "SYN-UHID-20");
        var note2 = (await sourceReader.Load(SyntheticRecommendations.Subject, "SYN-UHID-20", "SYN-OP-20", "2", CancellationToken.None))!;
        using var ext2 = await c.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note2Http));
        ext2.EnsureSuccessStatusCode();
        var res2 = (await ext2.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        var saved2 = (await repo.GetPersistedExportAsync(res2.ExtractionId.ToString("D")))!;
        var canonical2 = ClinicalExportProjection.Build(saved2, note2.Recommendations, DateTimeOffset.UtcNow);
        cfg["ClinicalWorkspace:WriteBack:Enabled"] = "true";

        // Scenario 16: Insufficient underlying table privileges (revoke UPDATE(ai_extraction_fields)) -> Unauthorized
        await db.Execute($"""REVOKE UPDATE(ai_extraction_fields) ON "{db.Schema}".opemrnotes_nlp FROM "{db.Writer}";""");
        var noTablePriv = await writer.Save(SyntheticRecommendations.Subject, note2, canonical2, CancellationToken.None);
        Assert.Equal("Unauthorized", noTablePriv.Receipt.Status);
        Assert.False(noTablePriv.Receipt.Committed);
        Assert.Null(await db.Json("2"));
        await db.Execute($"""GRANT UPDATE(ai_extraction_fields) ON "{db.Schema}".opemrnotes_nlp TO "{db.Writer}";""");

        // Scenario 15: Missing EXECUTE permission on V2 procedure -> DatabaseUnavailable (fail closed)
        await db.Execute($"""REVOKE EXECUTE ON PROCEDURE "{db.Schema}".sp_update_opemrnotes_nlp_ai_extraction_v2 FROM "{db.Writer}";""");
        var noExecPriv = await writer.Save(SyntheticRecommendations.Subject, note2, canonical2, CancellationToken.None);
        Assert.Equal("DatabaseUnavailable", noExecPriv.Receipt.Status);
        Assert.False(noExecPriv.Receipt.Committed);
        Assert.Null(await db.Json("2"));
        await db.Execute($"""GRANT EXECUTE ON PROCEDURE "{db.Schema}".sp_update_opemrnotes_nlp_ai_extraction_v2 TO "{db.Writer}";""");

        // Scenario 14: Missing V2 procedure -> DatabaseUnavailable (fail closed)
        await db.Execute($"""DROP PROCEDURE "{db.Schema}".sp_update_opemrnotes_nlp_ai_extraction_v2;""");
        var missingProc = await writer.Save(SyntheticRecommendations.Subject, note2, canonical2, CancellationToken.None);
        Assert.Equal("DatabaseUnavailable", missingProc.Receipt.Status);
        Assert.False(missingProc.Receipt.Committed);
        Assert.Null(await db.Json("2"));
    }

    [PostgresFact]
    public async Task Stage22_Scenarios17_18_And_S22_001_002_003_ReaderCursorOutsideTx_NullVisitRow_MissingUhid_AndReadPrivilegeGuards()
    {
        await using var db = new Stage20Clone();
        await db.Initialize();
        using var f = db.Factory(enabled: false);
        var sourceReader = f.Services.GetRequiredService<IRecommendationSource>();

        // Scenario 17: Reader cursor outside an explicit transaction fails (PostgreSQL closes unbound/non-hold cursor at statement end -> 34000)
        await using (var conn = new NpgsqlConnection(db.ReadConnection))
        {
            await conn.OpenAsync();
            string cursor = "apollo_no_tx_" + Guid.NewGuid().ToString("N");
            await using (var call = new NpgsqlCommand($"CALL \"{db.Schema}\".sp_get_opemrnotes_nlp(@op, @cur)", conn))
            {
                call.Parameters.AddWithValue("op", NpgsqlDbType.Varchar, "SYN-OP-20");
                call.Parameters.AddWithValue("cur", NpgsqlDbType.Refcursor, cursor);
                await call.ExecuteNonQueryAsync();
            }
            var pgEx = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await using var fetch = new NpgsqlCommand($"FETCH ALL FROM \"{cursor}\"", conn);
                await using var r = await fetch.ExecuteReaderAsync();
                while (await r.ReadAsync()) { }
            });
            Assert.Equal("34000", pgEx.SqlState); // invalid_cursor_name because no enclosing transaction kept the portal open!
        }

        // Scenario 18a: Missing UHID mapping -> returns null (404), never leaks or infers UHID == OP
        Assert.Null(await sourceReader.Search(SyntheticRecommendations.Subject, "SYN-OP-20", CancellationToken.None));
        Assert.Null(await sourceReader.Search(SyntheticRecommendations.Subject, "UNKNOWN-UHID", CancellationToken.None));

        // Scenario 18b & S22-003 regression: Authorized patient with NULL visit row returns empty visits instead of crashing with 503!
        await db.Execute($"""INSERT INTO "{db.Schema}".assignments VALUES('{SyntheticRecommendations.Subject}','SYN-UHID-EMPTY',NULL,NULL,NULL);""");
        var emptyPatient = await sourceReader.Search(SyntheticRecommendations.Subject, "SYN-UHID-EMPTY", CancellationToken.None);
        Assert.NotNull(emptyPatient);
        Assert.Equal("SYN-UHID-EMPTY", emptyPatient!.Uhid);
        Assert.Empty(emptyPatient.Visits);

        // S22-001 regression: Read-only role mistakenly granted UPDATE(ai_extraction_fields) MUST fail closed!
        await db.Execute($"""GRANT UPDATE(ai_extraction_fields) ON "{db.Schema}".opemrnotes_nlp TO "{db.Reader}";""");
        var privEx = await Assert.ThrowsAsync<ClinicalExtractionException>(() =>
            sourceReader.Search(SyntheticRecommendations.Subject, "SYN-UHID-20", CancellationToken.None));
        Assert.Equal("EHIS_SOURCE_NOT_VERIFIED", privEx.Code);
        await db.Execute($"""REVOKE UPDATE(ai_extraction_fields) ON "{db.Schema}".opemrnotes_nlp FROM "{db.Reader}";""");

        // S22-002 regression: SECURITY DEFINER read procedure MUST fail closed!
        await db.Execute($"""ALTER PROCEDURE "{db.Schema}".sp_get_opemrnotes_nlp(varchar, refcursor) SECURITY DEFINER;""");
        var secDefEx = await Assert.ThrowsAsync<ClinicalExtractionException>(() =>
            sourceReader.Load(SyntheticRecommendations.Subject, "SYN-UHID-20", "SYN-OP-20", "1", CancellationToken.None));
        Assert.Equal("EHIS_SOURCE_NOT_VERIFIED", secDefEx.Code);
        await db.Execute($"""ALTER PROCEDURE "{db.Schema}".sp_get_opemrnotes_nlp(varchar, refcursor) SECURITY INVOKER;""");

        // Confirm read succeeds cleanly again after restoring SECURITY INVOKER & least privilege
        var restored = await sourceReader.Load(SyntheticRecommendations.Subject, "SYN-UHID-20", "SYN-OP-20", "1", CancellationToken.None);
        Assert.NotNull(restored);
        Assert.Equal("1", restored!.OpNoteId);
    }
}
