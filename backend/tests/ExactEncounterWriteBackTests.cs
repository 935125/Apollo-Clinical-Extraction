using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Apollo.Backend.Emr;
using Apollo.Backend.Storage;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace Apollo.Backend.Tests;

public sealed class ExactEncounterWriteBackTests
{
    [Theory]
    [InlineData("sp_update_opemrnotes_nlp_ai_extraction")]
    [InlineData("SP_UPDATE_OPEMRNOTES_NLP_AI_EXTRACTION")]
    public void OpWideProcedureIsRejectedDespiteAllLegacyApprovals(string procedure)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ClinicalWorkspace:SourceKind"] = "EhisProcedure",
            ["ClinicalWorkspace:Ehis:MappingApproved"] = "true",
            ["ClinicalWorkspace:Ehis:ProcedureReadOnlyApproved"] = "true",
            ["ClinicalWorkspace:Ehis:ApprovalReference"] = "SYNTHETIC",
            ["ClinicalWorkspace:Ehis:ExpectedReadRole"] = "l3_1080656",
            ["ClinicalWorkspace:WriteBack:Enabled"] = "true",
            ["ClinicalWorkspace:WriteBack:Procedure"] = procedure,
            ["ClinicalWorkspace:WriteBack:SingleRowWriteBackApproved"] = "true",
            ["ClinicalWorkspace:WriteBack:ExactNoteContractApprovalReference"] = "SYNTHETIC",
            ["ClinicalWorkspace:WriteBack:DbaApprovalReference"] = "SYNTHETIC",
            ["ClinicalWorkspace:WriteBack:ExpectedWriteRole"] = "l3_1080656",
            ["ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256"] = new string('a', 64),
            ["ConnectionStrings:HospitalReadOnly"] = "Host=127.0.0.1;Database=unused"
        }).Build();

        var caps = ClinicalExtractionWriteBackService.Capabilities(config);
        Assert.False(caps.SafeWriteBackEligible);
        Assert.False(caps.SuppliedV1ProductionEligible);
        Assert.Contains(EhisClinicalExtractionStoredProcedureWriter.Name, caps.BlockReason!);
        config["ClinicalWorkspace:WriteBack:Procedure"] = EhisClinicalExtractionStoredProcedureWriter.Name;
        Assert.True(ClinicalExtractionWriteBackService.Enabled(config));
        // Omitting ExpectedWriteRole falls back to ExpectedReadRole; omitting HospitalWriteBack falls back to HospitalReadOnly.
        config["ClinicalWorkspace:WriteBack:ExpectedWriteRole"] = null;
        Assert.True(ClinicalExtractionWriteBackService.Enabled(config));
        Assert.Equal("l3_1080656", ClinicalExtractionWriteBackService.EffectiveWriteRole(config));
    }

    [PostgresFact]
    public Task SameOpDifferentEncounterMessages_SaveIndependently() => SaveTwoEncounters(false);

    [PostgresFact]
    public Task SameOpIdenticalEncounterMessages_SaveIndependently() => SaveTwoEncounters(true);

    [PostgresFact]
    public async Task DeploymentProcedure_SavesJsonAndTimestamp_ForBothTimestampTypesAndPrecisions()
    {
        foreach(string type in new[]{"timestamp","timestamptz","timestamp(0)","timestamp(3)","timestamptz(0)","timestamptz(3)"})
        {
            await using var db=new Stage20Clone();
            await db.Initialize(type,deployableProcedure:true);
            // Production grants column SELECT only; unrelated hospital columns must not be required.
            await db.Execute($"""
                ALTER TABLE "{db.Schema}".opemrnotes_nlp ADD COLUMN unrelated_hospital_column text;
                REVOKE SELECT ON "{db.Schema}".opemrnotes_nlp FROM "{db.Role}";
                GRANT SELECT(id,opnumber,message,createddate,updateddate,ai_extraction_fields) ON "{db.Schema}".opemrnotes_nlp TO "{db.Role}";
                """);
            using var factory=db.Factory();
            factory.Azure.CandidateOverride=Stage19ExportTests.Candidate();
            using var client=factory.AuthorizedClient();
            await WorkspaceFactory.Csrf(client);
            var note=await Stage20Clone.Load(client);
            var sibling=await Stage20Clone.Load(client,"2");
            using var response=await client.PostAsJsonAsync(WorkspaceFactory.Base+"/extract",WorkspaceFactory.Request(note));
            response.EnsureSuccessStatusCode();
            var result=(await response.Content.ReadFromJsonAsync<WorkspaceResult>())!;
            Assert.Equal("Saved",result.HospitalSave!.Status);
            Assert.True(result.HospitalSave.Committed);
            Assert.Equal("1",(await db.Json())!.Value.GetProperty("source").GetProperty("opNoteId").GetString());
            var after=await Stage20Clone.Load(client);
            Assert.NotEqual(note.SourceUpdatedAt,after.SourceUpdatedAt);
            Assert.Equal(note.SourceVersion,after.SourceVersion);
            Assert.Equal(sibling.SourceUpdatedAt,(await Stage20Clone.Load(client,"2")).SourceUpdatedAt);
            Assert.Null(await db.Json("2"));

            using var retry=await client.PostAsJsonAsync(WorkspaceFactory.Base+"/writeback/retry",WorkspaceFactory.Request(after));
            retry.EnsureSuccessStatusCode();
            Assert.Equal("AlreadySaved",(await retry.Content.ReadFromJsonAsync<WorkspaceResult>())!.HospitalSave!.Status);
            Assert.Equal(after.SourceUpdatedAt,(await Stage20Clone.Load(client)).SourceUpdatedAt);
            Assert.Equal(1,factory.Azure.Calls);
        }
    }

    [PostgresFact]
    public async Task IncorrectOrMissingUpdateTimestamp_RollsBackJsonAndTimestamp()
    {
        foreach(string mutation in new[]{"NEW.updateddate=OLD.updateddate", "NEW.updateddate=NULL", "NEW.updateddate=NEW.updateddate+interval '1 second'"})
        {
            await using var db=new Stage20Clone();await db.Initialize();
            await db.Execute($$"""
                CREATE FUNCTION "{{db.Schema}}".bad_timestamp() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN {{mutation}}; RETURN NEW; END $$;
                CREATE TRIGGER bad_timestamp BEFORE UPDATE ON "{{db.Schema}}".opemrnotes_nlp FOR EACH ROW EXECUTE FUNCTION "{{db.Schema}}".bad_timestamp();
                """);
            using var factory=db.Factory();factory.Azure.CandidateOverride=Stage19ExportTests.Candidate();
            using var client=factory.AuthorizedClient();await WorkspaceFactory.Csrf(client);
            var before=await Stage20Clone.Load(client);
            using var response=await client.PostAsJsonAsync(WorkspaceFactory.Base+"/extract",WorkspaceFactory.Request(before));
            response.EnsureSuccessStatusCode();
            var result=(await response.Content.ReadFromJsonAsync<WorkspaceResult>())!;
            Assert.Equal("SaveConflict",result.HospitalSave!.Status);
            Assert.False(result.HospitalSave.Committed);
            Assert.Contains("updateddate",result.HospitalSave.Detail);
            Assert.Null(await db.Json());Assert.Null(await db.Json("2"));
            var after=await Stage20Clone.Load(client);
            Assert.Equal(before.SourceUpdatedAt,after.SourceUpdatedAt);
            Assert.Equal(before.Recommendations,after.Recommendations);
            Assert.True(result.Extraction!.Saved); // Apollo persistence remains available after hospital rollback.
        }
    }

    [PostgresFact]
    public async Task EhisSearchOffersOnlyExistingAuthorizedOpAndNotePairs()
    {
        await using var db = new Stage20Clone();
        await db.Initialize();
        // Access mappings can outlive notes or contain a stale OP/note pairing.
        await db.Execute($"""
            INSERT INTO "{db.Schema}".assignments
            SELECT subject_id,uhid,opnumber,'404',visit_date FROM "{db.Schema}".assignments WHERE opnote_id='1';
            INSERT INTO "{db.Schema}".assignments
            SELECT subject_id,uhid,opnumber,'3',visit_date FROM "{db.Schema}".assignments WHERE opnote_id='1';
            """);
        using var factory = db.Factory();
        var source = factory.Services.GetRequiredService<IRecommendationSource>();
        foreach (var patient in new[]
        {
            await source.Search(SyntheticRecommendations.Subject, "SYN-UHID-20", default),
            await source.SearchByOpNumber(SyntheticRecommendations.Subject, "SYN-OP-20", default)
        })
            Assert.Equal(new[] { "1", "2" }, patient!.Visits.Select(v => v.OpNoteId).Order());

        Assert.Null(await source.SearchByOpNumber(Guid.NewGuid(), "SYN-OP-20", default));
        await db.Execute($"DELETE FROM \"{db.Schema}\".opemrnotes_nlp WHERE opnumber='SYN-OP-20'");
        Assert.Empty((await source.SearchByOpNumber(SyntheticRecommendations.Subject, "SYN-OP-20", default))!.Visits);
    }

    private static async Task SaveTwoEncounters(bool identicalMessages)
    {
        await using var db = new Stage20Clone();
        await db.Initialize();
        if (identicalMessages)
            await db.Execute($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET message=(SELECT message FROM \"{db.Schema}\".opemrnotes_nlp WHERE id='1') WHERE id='2'");
        using var factory = db.Factory();
        factory.Azure.CandidateOverride = Stage19ExportTests.Candidate();
        using var client = factory.AuthorizedClient();
        await WorkspaceFactory.Csrf(client);
        // Production deploys migrations before requests; initialize this disposable fixture before concurrency.
        await ((SqlExtractionRepository)factory.Services.GetRequiredService<IExtractionRepository>()).EnsureSchemaAsync();
        var first = await Stage20Clone.Load(client);
        var second = await Stage20Clone.Load(client, "2");
        Assert.Equal(first.OpNumber, second.OpNumber);
        Assert.NotEqual(first.OpNoteId, second.OpNoteId);
        Assert.Equal(identicalMessages, first.Recommendations == second.Recommendations);

        async Task<WorkspaceResult> Extract(RecommendationSnapshot note)
        {
            using var response = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note));
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        }

        // Concurrent extractions for the same OP must lock and update separate encounter note rows.
        var results = await Task.WhenAll(Extract(first), Extract(second));
        Assert.All(results, result => Assert.Equal("Saved", result.HospitalSave!.Status));
        Assert.NotEqual(results[0].ExtractionId, results[1].ExtractionId);
        var firstJson = (await db.Json("1"))!.Value;
        var secondJson = (await db.Json("2"))!.Value;
        foreach (var (json, note, result) in new[] { (firstJson, first, results[0]), (secondJson, second, results[1]) })
        {
            Assert.Equal(note.OpNumber, json.GetProperty("source").GetProperty("opNumber").GetString());
            Assert.Equal(note.OpNoteId, json.GetProperty("source").GetProperty("opNoteId").GetString());
            Assert.Equal(result.ExtractionId.ToString(), json.GetProperty("extraction").GetProperty("extractionId").GetString());
        }
        Assert.Null(await db.Json("3"));
        var firstReloaded = await Stage20Clone.Load(client);
        var secondReloaded = await Stage20Clone.Load(client, "2");
        Assert.NotNull(firstReloaded.SourceUpdatedAt);
        Assert.NotNull(secondReloaded.SourceUpdatedAt);
        Assert.NotEqual(first.SourceUpdatedAt, firstReloaded.SourceUpdatedAt);
        Assert.NotEqual(second.SourceUpdatedAt, secondReloaded.SourceUpdatedAt);
        Assert.Equal(first.SourceVersion, firstReloaded.SourceVersion);
        Assert.Equal(second.SourceVersion, secondReloaded.SourceVersion);

        Assert.Equal("AlreadySaved", (await Extract(secondReloaded)).HospitalSave!.Status);
        Assert.Equal(secondReloaded.SourceUpdatedAt, (await Stage20Clone.Load(client, "2")).SourceUpdatedAt);
        Assert.True(JsonElement.DeepEquals(firstJson, (await db.Json("1"))!.Value));
        Assert.True(JsonElement.DeepEquals(secondJson, (await db.Json("2"))!.Value));
        Assert.Equal(2, factory.Azure.Calls);
    }

    [PostgresFact]
    public async Task DatabaseProcedureRejectsMismatchedOpNotePairsAndSourceStores()
    {
        await using var db = new Stage20Clone();
        await db.Initialize();
        using var factory = db.Factory();
        factory.Azure.CandidateOverride = Stage19ExportTests.Candidate();
        using var client = factory.AuthorizedClient();
        await WorkspaceFactory.Csrf(client);
        var note = await Stage20Clone.Load(client);
        using var extraction = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note));
        extraction.EnsureSuccessStatusCode();
        var original = (await db.Json())!.Value;
        await using var connection = new NpgsqlConnection(db.RoleConnection);
        await connection.OpenAsync();

        // Use the restricted writer directly, so these assertions exercise SQL rather than HTTP validation.
        foreach (var (id, op, system, documentId) in new[]
        {
            ("2", note.OpNumber, EhisRecommendationSource.SystemName, "1"), // Document belongs to another note.
            ("2", "SYN-OP-OTHER", EhisRecommendationSource.SystemName, "2"), // Valid IDs, wrong OP/note pairing.
            ("2", note.OpNumber, "wards.opnotes", "2"), // Same IDs from a different source table.
            ("404", note.OpNumber, EhisRecommendationSource.SystemName, "404") // No destination: never insert.
        })
        {
            var document = JsonNode.Parse(original.GetRawText())!;
            document["source"]!["opNoteId"] = documentId;
            document["source"]!["opNumber"] = op;
            document["source"]!["sourceSystem"] = system;
            await using var call = new NpgsqlCommand(
                $"CALL \"{db.Schema}\".sp_update_opemrnotes_nlp_ai_extraction_v2(@id,@op,@subject,@uhid,@message,@version,@document,NULL,NULL)", connection);
            call.Parameters.AddWithValue("id", id);
            call.Parameters.AddWithValue("op", NpgsqlDbType.Varchar, op);
            call.Parameters.AddWithValue("subject", SyntheticRecommendations.Subject);
            call.Parameters.AddWithValue("uhid", note.Uhid);
            call.Parameters.AddWithValue("message", note.Recommendations);
            call.Parameters.AddWithValue("version", DateTime.Parse(note.SourceUpdatedAt!, System.Globalization.CultureInfo.InvariantCulture).ToUniversalTime());
            call.Parameters.AddWithValue("document", NpgsqlDbType.Jsonb, document.ToJsonString());
            await using var result = await call.ExecuteReaderAsync();
            Assert.True(await result.ReadAsync());
            Assert.Equal("Rejected", result.GetString(0));
            Assert.Equal(0, result.GetInt32(1));
        }
        Assert.True(JsonElement.DeepEquals(original, (await db.Json())!.Value));
        Assert.Null(await db.Json("2"));
        Assert.Null(await db.Json("3"));
        Assert.Null(await db.Json("404"));

        // Procedure configuration changes cannot make the low-level writer invoke V1 either.
        factory.Services.GetRequiredService<IConfiguration>()["ClinicalWorkspace:WriteBack:Procedure"] = EhisClinicalExtractionStoredProcedureWriter.SuppliedV1Name;
        await using var transaction = await connection.BeginTransactionAsync();
        await Assert.ThrowsAsync<Apollo.Backend.Clinical.ClinicalExtractionException>(() =>
            factory.Services.GetRequiredService<IEhisClinicalExtractionStoredProcedureWriter>().Execute(
                connection, transaction, '"' + db.Schema + '"', SyntheticRecommendations.Subject, note, original, default));
    }

    [PostgresFact]
    public async Task WriteBackRetryEndpoint_CommitsPersistedExtractionWithoutExtraFoundryCalls()
    {
        await using var db = new Stage20Clone();
        await db.Initialize();
        using var factory = db.Factory(enabled: false);
        factory.Azure.CandidateOverride = Stage19ExportTests.Candidate();
        using var client = factory.AuthorizedClient();
        await WorkspaceFactory.Csrf(client);

        var note = await Stage20Clone.Load(client);
        using var initial = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note));
        initial.EnsureSuccessStatusCode();
        var initialResult = (await initial.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("Disabled", initialResult.HospitalSave!.Status);
        Assert.Null(await db.Json("1"));
        Assert.Equal(1, factory.Azure.Calls);

        // Enable exact-note V2 writeback and invoke /writeback/retry -> commits without calling Foundry again.
        factory.Services.GetRequiredService<IConfiguration>()["ClinicalWorkspace:WriteBack:Enabled"] = "true";
        using var retry = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/writeback/retry", WorkspaceFactory.Request(note));
        retry.EnsureSuccessStatusCode();
        var retryResult = (await retry.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("Saved", retryResult.HospitalSave!.Status);
        Assert.True(retryResult.HospitalSave.Committed);
        Assert.Equal(1, factory.Azure.Calls);
        Assert.NotNull(await db.Json("1"));
        Assert.Null(await db.Json("2"));
        var reloaded = await Stage20Clone.Load(client);
        Assert.NotEqual(note.SourceUpdatedAt, reloaded.SourceUpdatedAt);
    }

    [PostgresFact]
    public async Task LiveEhishydSchema_Int4IdAndJsonbMessage_UpdatesOnlyExactNoteAndUpdatedDate()
    {
        await using var db = new Stage20Clone();
        await db.Initialize("timestamp", deployableProcedure: true, intId: true, jsonbMessage: true);
        using var factory = db.Factory();
        factory.Azure.CandidateOverride = Stage19ExportTests.Candidate();
        using var client = factory.AuthorizedClient();
        await WorkspaceFactory.Csrf(client);

        var first = await Stage20Clone.Load(client, "1");
        var sibling = await Stage20Clone.Load(client, "2");
        Assert.Equal(first.OpNumber, sibling.OpNumber);
        Assert.Equal(Stage19ExportTests.Note, first.Recommendations);
        var messageBefore = await db.MessageBytes("1");

        using var response = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(first));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var result = (await response.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("Saved", result.HospitalSave!.Status);
        Assert.True(result.HospitalSave.Committed);

        var savedJson = (await db.Json("1"))!.Value;
        Assert.Equal("1", savedJson.GetProperty("source").GetProperty("opNoteId").GetString());
        Assert.Null(await db.Json("2"));
        Assert.Null(await db.Json("3"));
        Assert.Equal(messageBefore, await db.MessageBytes("1"));

        var firstAfter = await Stage20Clone.Load(client, "1");
        var siblingAfter = await Stage20Clone.Load(client, "2");
        Assert.NotEqual(first.SourceUpdatedAt, firstAfter.SourceUpdatedAt);
        Assert.Equal(first.SourceVersion, firstAfter.SourceVersion);
        Assert.Equal(sibling.SourceUpdatedAt, siblingAfter.SourceUpdatedAt);

        using var retry = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/writeback/retry", WorkspaceFactory.Request(firstAfter));
        retry.EnsureSuccessStatusCode();
        var retryResult = (await retry.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("AlreadySaved", retryResult.HospitalSave!.Status);
        Assert.Equal(firstAfter.SourceUpdatedAt, (await Stage20Clone.Load(client, "1")).SourceUpdatedAt);
        Assert.Equal(1, factory.Azure.Calls);
    }

    [PostgresFact]
    public async Task SharedSingleRole_DefaultsExpectedWriteRoleAndConnection_AndEnforcesColumnBoundary()
    {
        await using var db = new Stage20Clone();
        await db.Initialize("timestamp", deployableProcedure: true, intId: true, jsonbMessage: true);
        using var factory = db.Factory();
        // Blank ExpectedWriteRole and HospitalWriteBack so both fall back to ExpectedReadRole and HospitalReadOnly (isolated from local User Secrets).
        factory.ExtraConfiguration["ClinicalWorkspace:WriteBack:ExpectedWriteRole"] = "";
        factory.ExtraConfiguration["ConnectionStrings:HospitalWriteBack"] = "";
        factory.Azure.CandidateOverride = Stage19ExportTests.Candidate();
        using var client = factory.AuthorizedClient();
        await WorkspaceFactory.Csrf(client);

        var note = await Stage20Clone.Load(client, "1");
        using var response = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var result = (await response.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("Saved", result.HospitalSave!.Status);
        Assert.True(result.HospitalSave.Committed);
        Assert.NotNull(await db.Json("1"));
        Assert.Null(await db.Json("2"));

        var sourceReader = factory.Services.GetRequiredService<IRecommendationSource>();
        var serverNote = (await sourceReader.Load(SyntheticRecommendations.Subject, "SYN-UHID-20", "SYN-OP-20", "1", CancellationToken.None))!;
        var writerService = factory.Services.GetRequiredService<IClinicalExtractionWriteBackService>();
        var persisted = (await factory.Services.GetRequiredService<IExtractionRepository>().GetPersistedExportAsync(result.ExtractionId.ToString()))!;
        var canonical = Apollo.Backend.Exports.ClinicalExportProjection.Build(persisted, serverNote.Recommendations, DateTimeOffset.UtcNow);

        // Source-column UPDATE or broad DML must still fail closed on both read and writeback.
        foreach (string extraGrant in new[] { "UPDATE(id)", "UPDATE(opnumber)", "UPDATE(message)", "UPDATE(createddate)", "INSERT", "DELETE", "TRUNCATE" })
        {
            await db.Execute($"""GRANT {extraGrant} ON "{db.Schema}".opemrnotes_nlp TO "{db.Role}";""");
            try
            {
                using var blockedRead = await client.GetAsync(WorkspaceFactory.Base + "/patients?uhid=SYN-UHID-20");
                Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, blockedRead.StatusCode);

                var writeOutcome = await writerService.Save(SyntheticRecommendations.Subject, serverNote, canonical, CancellationToken.None);
                Assert.Equal("Unauthorized", writeOutcome.Receipt.Status);
                Assert.False(writeOutcome.Receipt.Committed);
            }
            finally
            {
                await db.Execute($"""REVOKE {extraGrant} ON "{db.Schema}".opemrnotes_nlp FROM "{db.Role}";""");
            }
        }
    }

    [PostgresFact]
    public async Task DirectSpGetContract_WithoutAccessView_LoadsByOpNumberAndWritesExactNoteV2()
    {
        await using var db = new Stage20Clone();
        await db.Initialize("timestamp", deployableProcedure: true, intId: true, jsonbMessage: true);
        // Mirror live ehishyd: no apollo_clinical_access view exists; OP search and load run via sp_get_opemrnotes_nlp.
        await db.Execute($"""DROP VIEW "{db.Schema}".apollo_clinical_access;""");
        using var factory = db.Factory();
        factory.ExtraConfiguration["ClinicalWorkspace:Ehis:AccessView"] = "";
        factory.Azure.CandidateOverride = Stage19ExportTests.Candidate();
        using var client = factory.AuthorizedClient();
        await WorkspaceFactory.Csrf(client);

        var visits = await client.GetFromJsonAsync<PatientVisits>(WorkspaceFactory.Base + "/encounters?opNumber=SYN-OP-20");
        Assert.NotNull(visits);
        Assert.Equal("OP-REF:SYN-OP-20", visits!.Uhid);
        Assert.Equal(new[] { "1", "2" }, visits.Visits.Select(v => v.OpNoteId).Order());

        var note1 = await Stage20Clone.Load(client, "1", "SYN-OP-20", visits.Uhid);
        var note2 = await Stage20Clone.Load(client, "2", "SYN-OP-20", visits.Uhid);
        Assert.Equal(Stage19ExportTests.Note, note1.Recommendations);

        using var response = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/extract", WorkspaceFactory.Request(note1));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var result = (await response.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        Assert.Equal("Saved", result.HospitalSave!.Status);
        Assert.True(result.HospitalSave.Committed);
        Assert.NotNull(await db.Json("1"));
        Assert.Null(await db.Json("2"));
        Assert.Equal(note2.SourceUpdatedAt, (await Stage20Clone.Load(client, "2", "SYN-OP-20", visits.Uhid)).SourceUpdatedAt);

        var reloaded1 = await Stage20Clone.Load(client, "1", "SYN-OP-20", visits.Uhid);
        using var retry = await client.PostAsJsonAsync(WorkspaceFactory.Base + "/writeback/retry", WorkspaceFactory.Request(reloaded1));
        retry.EnsureSuccessStatusCode();
        Assert.Equal("AlreadySaved", (await retry.Content.ReadFromJsonAsync<WorkspaceResult>())!.HospitalSave!.Status);
        Assert.Equal(1, factory.Azure.Calls);
    }
}
