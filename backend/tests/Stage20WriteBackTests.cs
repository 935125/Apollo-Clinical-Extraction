using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Apollo.Backend.Emr;
using Apollo.Backend.Exports;
using Apollo.Backend.Storage;
using Apollo.Backend.Workspace;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Apollo.Backend.Tests;

/// <summary>Only cx_audit_test and uniquely named fixture-owned schemas/roles. Never a hospital instance.</summary>
public sealed class Stage20Clone : IAsyncDisposable
{
    public readonly IsolatedDatabase Db=new();
    public string Schema=>Db.Schema+"_ehis";
    public string Role=>Db.Schema+"_ehis_user";
    public string ApolloConnection=>new NpgsqlConnectionStringBuilder(Db.ConnectionString){Pooling=false}.ConnectionString;
    public string RoleConnection=>new NpgsqlConnectionStringBuilder(Db.ConnectionString){Username=Role,Options="",Pooling=false}.ConnectionString;
    public string OwnerRole=>Db.Schema+"_owner";
    public string GuardRole=>Db.Schema+"_guard";
    public string WriterRole=>Db.Schema+"_writer";
    public string SecurityMigrationDigest { get; private set; } = "";
    public string MutationGuardDigest { get; private set; } = "";
    public string ProcedureDigest { get; private set; } = "";
    public async Task Initialize(string updatedDateType="timestamptz",bool deployableProcedure=false,bool intId=false,bool jsonbMessage=false)
    {
        if(updatedDateType is not ("timestamp" or "timestamptz" or "timestamp(0)" or "timestamp(3)" or "timestamptz(0)" or "timestamptz(3)"))
            throw new ArgumentException("Unsupported fixture timestamp type",nameof(updatedDateType));
        await Db.Initialize();
        await using var c=new NpgsqlConnection(ApolloConnection);await c.OpenAsync();
        string idColumnType = intId ? "int4" : "text";
        string messageColumnType = jsonbMessage ? "jsonb" : "text";
        // Role names and schema are generated GUID identifiers owned by this synthetic fixture, never existing hospital roles.
        string ddl=$$"""
            CREATE SCHEMA "{{Schema}}";
            CREATE ROLE "{{Role}}" LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
            CREATE ROLE "{{OwnerRole}}" NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
            CREATE ROLE "{{GuardRole}}" NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
            CREATE ROLE "{{WriterRole}}" NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
            CREATE TABLE "{{Schema}}".opemrnotes_nlp(id {{idColumnType}} PRIMARY KEY,opnumber varchar NOT NULL,message {{messageColumnType}},createddate {{updatedDateType}} NOT NULL,updateddate {{updatedDateType}},ai_extraction_fields jsonb);
            CREATE TABLE "{{Schema}}".assignments(subject_id uuid,uhid text,opnumber text,opnote_id text,visit_date timestamptz);
            CREATE VIEW "{{Schema}}".apollo_clinical_access AS SELECT * FROM "{{Schema}}".assignments;
            CREATE PROCEDURE "{{Schema}}".sp_get_opemrnotes_nlp(IN chosen_op varchar(50),INOUT note_cursor refcursor)
            LANGUAGE plpgsql AS $procedure$ BEGIN
              OPEN note_cursor FOR SELECT id,opnumber,message,createddate,updateddate FROM "{{Schema}}".opemrnotes_nlp WHERE opnumber=chosen_op ORDER BY id;
            END $procedure$;
            GRANT USAGE ON SCHEMA "{{Schema}}" TO "{{Role}}";
            GRANT SELECT ON "{{Schema}}".opemrnotes_nlp,"{{Schema}}".apollo_clinical_access TO "{{Role}}";
            GRANT UPDATE(ai_extraction_fields, updateddate) ON "{{Schema}}".opemrnotes_nlp TO "{{Role}}";
            REVOKE ALL ON PROCEDURE "{{Schema}}".sp_get_opemrnotes_nlp(varchar,refcursor) FROM PUBLIC;
            GRANT EXECUTE ON PROCEDURE "{{Schema}}".sp_get_opemrnotes_nlp(varchar,refcursor) TO "{{Role}}";
            """;
        await using(var cmd=new NpgsqlCommand(ddl,c))await cmd.ExecuteNonQueryAsync();
        string proposal = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..","..","..","..","db","hospital-proposals",
            deployableProcedure?"DEPLOY__ehis_exact_note_v2.sql":"STAGE21__exact_note_v2_REVIEW_ONLY.sql"));
        string procedureSql=await File.ReadAllTextAsync(proposal);
        if(deployableProcedure)
        {
            // Install the actual deployment procedure in the fixture schema, excluding psql's
            // deployment transaction and grants, which name the real hospital schema and roles.
            int start=procedureSql.IndexOf("CREATE OR REPLACE PROCEDURE",StringComparison.Ordinal);
            int end=procedureSql.IndexOf("REVOKE ALL ON PROCEDURE",start,StringComparison.Ordinal);
            procedureSql=procedureSql[start..end];
        }
        // Replace SQL object references while preserving the logical sourceSystem value in the JSON guard.
        string fixtureProcedure = procedureSql
            .Replace("'ehis.opemrnotes_nlp'", "'__logical_ehis_source__'", StringComparison.Ordinal)
            .Replace("ehis.", $"\"{Schema}\".", StringComparison.Ordinal)
            .Replace("'__logical_ehis_source__'", "'ehis.opemrnotes_nlp'", StringComparison.Ordinal);
        await Execute(fixtureProcedure);
        // Isolated fixture ACLs only. Remove PostgreSQL's implicit procedure privilege before approving the fingerprint.
        await Execute($"""REVOKE ALL ON PROCEDURE "{Schema}".sp_update_opemrnotes_nlp_ai_extraction_v2 FROM PUBLIC; GRANT EXECUTE ON PROCEDURE "{Schema}".sp_update_opemrnotes_nlp_ai_extraction_v2 TO "{Role}";""");
        foreach(var (id,op,uhid) in new[]{("1","SYN-OP-20","SYN-UHID-20"),("2","SYN-OP-20","SYN-UHID-20"),("3","SYN-OP-OTHER","SYN-UHID-OTHER")})
        {
            string noteText = id=="2"?Stage19ExportTests.Note+"\nReview after one week.":Stage19ExportTests.Note;
            string insertSql = $"INSERT INTO \"{Schema}\".opemrnotes_nlp VALUES(@id,@op,{(jsonbMessage ? "@text::jsonb" : "@text")},'2026-12-01 06:00Z','2026-12-01 07:00Z',NULL); INSERT INTO \"{Schema}\".assignments VALUES(@subject,@uhid,@op,@idText,'2026-12-01 06:00Z')";
            await using var cmd=new NpgsqlCommand(insertSql,c);
            if(intId) cmd.Parameters.AddWithValue("id",int.Parse(id));
            else cmd.Parameters.AddWithValue("id",id);
            cmd.Parameters.AddWithValue("idText",id);
            cmd.Parameters.AddWithValue("op",op);
            cmd.Parameters.AddWithValue("text",jsonbMessage ? JsonSerializer.Serialize(new { notes = noteText }) : noteText);
            cmd.Parameters.AddWithValue("subject",SyntheticRecommendations.Subject);cmd.Parameters.AddWithValue("uhid",uhid);await cmd.ExecuteNonQueryAsync();
        }
        await ApplySecurityMigration();
        await Execute($"INSERT INTO \"{Schema}\".apollo_database_principals VALUES ('{Role}'::regrole::oid,'{SyntheticRecommendations.Subject}',true)");
    }
    public async Task ApplySecurityMigration()
    {
        string path=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","..","..","..","db","hospital-proposals","V0014__disposable_clinical_authorization.sql"));
        string sql=await File.ReadAllTextAsync(path);
        SecurityMigrationDigest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sql))).ToLowerInvariant();
        sql=sql.Replace("__schema__",Schema).Replace("__runtime__",Role).Replace("__owner__",OwnerRole).Replace("__guard__",GuardRole).Replace("__writer__",WriterRole).Replace("__checksum__",SecurityMigrationDigest);
        await Execute(sql);
        async Task<string> Digest(string name)
        {
            await using var c=new NpgsqlConnection(ApolloConnection);await c.OpenAsync();
            await using var command=new NpgsqlCommand("SELECT encode(sha256(convert_to(pg_get_functiondef(p.oid),'UTF8')),'hex') FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname=@schema AND p.proname=@name",c);
            command.Parameters.AddWithValue("schema",Schema);command.Parameters.AddWithValue("name",name);
            return (string)(await command.ExecuteScalarAsync())!;
        }
        ProcedureDigest=await Digest(EhisClinicalExtractionStoredProcedureWriter.Name);
        MutationGuardDigest=await Digest("apollo_output_guard");
    }
    public WorkspaceFactory Factory(bool enabled=true) => new() {UseEhis=true,DatabaseConnection=ApolloConnection,AllowPartialExport=true,ValidationMode="FactLevelResilient",ExtraConfiguration=new() {
        ["ClinicalWorkspace:SourceKind"]="EhisProcedure",["ClinicalWorkspace:Ehis:Schema"]=Schema,["ClinicalWorkspace:Ehis:AccessView"]="apollo_clinical_access",["ClinicalWorkspace:Ehis:MappingApproved"]="true",["ClinicalWorkspace:Ehis:ProcedureReadOnlyApproved"]="true",
        ["ClinicalWorkspace:Ehis:ApprovalReference"]="OFFLINE-SYNTHETIC-CLONE-ONLY",["ClinicalWorkspace:Ehis:ExpectedReadRole"]=Role,
        ["ConnectionStrings:HospitalReadOnly"]=RoleConnection,["ConnectionStrings:HospitalWriteBack"]="",
        ["ClinicalWorkspace:WriteBack:ExactNoteContractApprovalReference"]="OFFLINE-SYNTHETIC-PROPOSAL-ONLY",
        ["ClinicalWorkspace:WriteBack:Procedure"]=EhisClinicalExtractionStoredProcedureWriter.Name,["ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256"]=ProcedureDigest,
        ["ClinicalWorkspace:Ehis:RequireDatabaseAuthorization"]="true",
        ["ClinicalWorkspace:WriteBack:ExpectedProcedureOwner"]=WriterRole,
        ["ClinicalWorkspace:WriteBack:ApprovedSecurityMigrationSha256"]=SecurityMigrationDigest,
        ["ClinicalWorkspace:WriteBack:ApprovedMutationGuardSha256"]=MutationGuardDigest,
        ["ClinicalWorkspace:WriteBack:Enabled"]=enabled.ToString(),["ClinicalWorkspace:WriteBack:DbaApprovalReference"]="OFFLINE-SYNTHETIC-CLONE-ONLY",["ClinicalWorkspace:WriteBack:ExpectedWriteRole"]=Role,["ClinicalWorkspace:WriteBack:AllowPartiallyVerified"]="true"
    }};
    public static async Task<RecommendationSnapshot> Load(HttpClient c,string id="1",string op="SYN-OP-20",string uhid="SYN-UHID-20") =>
        (await c.GetFromJsonAsync<RecommendationSnapshot>(WorkspaceFactory.Base+"/recommendations?uhid="+uhid+"&opNumber="+op+"&opNoteId="+id))!;
    public async Task Execute(string sql) {await using var c=new NpgsqlConnection(ApolloConnection);await c.OpenAsync();await using var cmd=new NpgsqlCommand(sql,c);await cmd.ExecuteNonQueryAsync();}
    public async Task<JsonElement?> Json(string id="1") {await using var c=new NpgsqlConnection(ApolloConnection);await c.OpenAsync();await using var cmd=new NpgsqlCommand($"SELECT ai_extraction_fields FROM \"{Schema}\".opemrnotes_nlp WHERE id::text=@id",c);cmd.Parameters.AddWithValue("id",id);return await cmd.ExecuteScalarAsync() is string s?JsonSerializer.Deserialize<JsonElement>(s):null;}
    public async Task<byte[]> MessageBytes(string id="1") {await using var c=new NpgsqlConnection(ApolloConnection);await c.OpenAsync();await using var cmd=new NpgsqlCommand($"SELECT convert_to(message::text,'UTF8') FROM \"{Schema}\".opemrnotes_nlp WHERE id::text=@id",c);cmd.Parameters.AddWithValue("id",id);return (byte[])(await cmd.ExecuteScalarAsync())!;}
    public async ValueTask DisposeAsync()
    {
        if(string.IsNullOrWhiteSpace(Db.ConnectionString))return; // Preserve initialization errors; no fixture objects could have been created yet.
        // Only this fixture's generated schema/roles; no shared role/grant/ownership changes.
        await Execute($"DROP SCHEMA IF EXISTS \"{Schema}\" CASCADE; DROP ROLE IF EXISTS \"{Role}\"; DROP ROLE IF EXISTS \"{OwnerRole}\"; DROP ROLE IF EXISTS \"{GuardRole}\"; DROP ROLE IF EXISTS \"{WriterRole}\";");await Db.DisposeAsync();
        using var ownPool=new NpgsqlConnection(Db.ConnectionString);NpgsqlConnection.ClearPool(ownPool);
    }
}
public sealed class Stage20WriteBackTests
{
    private sealed class CapturedLogs : ILoggerProvider
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Entries=new();
        public ILogger CreateLogger(string categoryName)=>new Capture(Entries);
        public void Dispose() { }
        private sealed class Capture(System.Collections.Concurrent.ConcurrentQueue<string> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState:notnull=>null;
            public bool IsEnabled(LogLevel level)=>true;
            public void Log<TState>(LogLevel level,EventId id,TState state,Exception? exception,Func<TState,Exception?,string> formatter)
                =>entries.Enqueue(formatter(state,exception)+(exception is null?"":" "+exception));
        }
    }
    private static string SaveUrl(string id,bool download=false)=>WorkspaceFactory.Base+$"/extractions/{id}/save-json"+(download?"?download=true":"");
    private static async Task<WorkspaceResult> Extract(WorkspaceFactory f,HttpClient c,RecommendationSnapshot note)
    {
        f.Azure.CandidateOverride=Stage19ExportTests.Candidate();
        using var response=await c.PostAsJsonAsync(WorkspaceFactory.Base+"/extract",WorkspaceFactory.Request(note));Assert.True(response.IsSuccessStatusCode,await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<WorkspaceResult>())!;
    }
    [Fact]
    public async Task DisabledWriteBack_JsonDownloadAndReceiptRemainOperational_NoInference()
    {
        using var f=new WorkspaceFactory {AllowPartialExport=true};f.Source.Override=Stage19ExportTests.Source();using var c=f.AuthorizedClient();await WorkspaceFactory.Csrf(c);
        var saved=Stage19ExportTests.Saved();await f.Repository.SaveExtractionAsync(saved.ExtractionId,saved);
        using var receipt=await c.PostAsJsonAsync(SaveUrl(saved.ExtractionId),WorkspaceFactory.Request(f.Source.Override));Assert.Equal(HttpStatusCode.Gone,receipt.StatusCode);
        using var download=await c.PostAsJsonAsync(SaveUrl(saved.ExtractionId,true),WorkspaceFactory.Request(f.Source.Override));Assert.True(download.IsSuccessStatusCode);
        Assert.False(download.Headers.Contains("X-Apollo-Writeback-Status"));
        var json=await download.Content.ReadFromJsonAsync<JsonElement>();Assert.Equal(ClinicalExportProjection.Version,json.GetProperty("schemaVersion").GetString());Assert.Equal(0,f.Azure.Calls);
    }
    [PostgresFact]
    public async Task EndToEnd_Refcursor_MultipleNotes_FoundryValidation_ApolloPersistence_ExactJsonbCommitAndReadback()
    {
        await using var db=new Stage20Clone();await db.Initialize();using var f=db.Factory();using var c=f.AuthorizedClient();await WorkspaceFactory.Csrf(c);
        var patient=await c.GetFromJsonAsync<PatientVisits>(WorkspaceFactory.Base+"/patients?uhid=SYN-UHID-20");Assert.Equal(2,patient!.Visits.Count);
        var first=await Stage20Clone.Load(c);var second=await Stage20Clone.Load(c,"2");Assert.NotEqual(first.Recommendations,second.Recommendations);Assert.Equal(EhisRecommendationSource.SystemName,first.SourceSystem);Assert.NotNull(first.SourceUpdatedAt);
        var before=await db.MessageBytes();var result=await Extract(f,c,first);Assert.Equal(first.Identity(),result.Extraction!.ModelMetadata.SourceIdentity);
        using var response=await c.PostAsJsonAsync(SaveUrl(result.ExtractionId.ToString(),true),WorkspaceFactory.Request(first));Assert.True(response.IsSuccessStatusCode,await response.Content.ReadAsStringAsync());Assert.Equal("Saved",result.HospitalSave!.Status);
        var downloaded=await response.Content.ReadFromJsonAsync<JsonElement>();var stored=await db.Json();Stage21ProcedureTests.AssertSameExtraction(downloaded,stored!.Value);Assert.Null(await db.Json("2"));
        Assert.Equal(first.Recommendations,(await Stage20Clone.Load(c)).Recommendations);Assert.Equal(first.SourceVersion,(await Stage20Clone.Load(c)).SourceVersion);
        Assert.Equal(before,await db.MessageBytes());
        Assert.Single(downloaded.GetProperty("medications").EnumerateArray());Assert.Equal(3,downloaded.GetProperty("careAdvice").GetArrayLength());Assert.Equal(1,downloaded.GetProperty("otherRecommendations").GetArrayLength());
        ClinicalExportFormats.ValidateJson(System.Text.Json.Nodes.JsonNode.Parse(downloaded.GetRawText())!);
        var duplicate=await Extract(f,c,first);Assert.Equal("AlreadySaved",duplicate.HospitalSave!.Status);
        foreach(string format in new[]{"fhir","csv"})Assert.True((await c.GetAsync(Stage19ExportTests.Url(first,result.ExtractionId.ToString(),format))).IsSuccessStatusCode);
        Assert.Equal(1,f.Azure.Calls);Assert.Equal(1,await db.Db.Count("extraction_runs"));
        await using var shared=new NpgsqlConnection(db.RoleConnection);await shared.OpenAsync();
        await using var roTx=await shared.BeginTransactionAsync();await using(var setRo=new NpgsqlCommand("SET TRANSACTION READ ONLY",shared,roTx))await setRo.ExecuteNonQueryAsync();
        await using var denied=new NpgsqlCommand($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET ai_extraction_fields='{{}}'",shared,roTx);
        Assert.Equal("25006",(await Assert.ThrowsAsync<PostgresException>(()=>denied.ExecuteNonQueryAsync())).SqlState);
    }
    [PostgresFact]
    public async Task SourceChanges_WrongPatientOpNote_ArbitraryId_AndCsrf_AreDenied()
    {
        await using var db=new Stage20Clone();await db.Initialize();using var f=db.Factory();using var c=f.AuthorizedClient();await WorkspaceFactory.Csrf(c);var note=await Stage20Clone.Load(c);var result=await Extract(f,c,note);
        foreach(var wrong in new[]{note with{Uhid="SYN-UHID-OTHER"},note with{OpNumber="SYN-OP-OTHER"},await Stage20Clone.Load(c,"2")})
            Assert.Equal(HttpStatusCode.NotFound,(await c.PostAsJsonAsync(SaveUrl(result.ExtractionId.ToString(),true),WorkspaceFactory.Request(wrong))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await c.PostAsJsonAsync(SaveUrl(Guid.NewGuid().ToString(),true),WorkspaceFactory.Request(note))).StatusCode);
        using var anon=f.CreateClient();Assert.Equal(HttpStatusCode.Unauthorized,(await anon.PostAsJsonAsync(SaveUrl(result.ExtractionId.ToString(),true),WorkspaceFactory.Request(note))).StatusCode);
        using var otherDoctor=f.AuthorizedClient(Guid.NewGuid());await WorkspaceFactory.Csrf(otherDoctor);Assert.Equal(HttpStatusCode.NotFound,(await otherDoctor.PostAsJsonAsync(SaveUrl(result.ExtractionId.ToString(),true),WorkspaceFactory.Request(note))).StatusCode);
        using var noCsrf=f.AuthorizedClient();Assert.Equal(HttpStatusCode.BadRequest,(await noCsrf.PostAsJsonAsync(SaveUrl(result.ExtractionId.ToString(),true),WorkspaceFactory.Request(note))).StatusCode);
        await db.Execute($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET message=message||E'\\nChanged',updateddate=updateddate+interval '1 second' WHERE id='1'");
        Assert.Equal(HttpStatusCode.Conflict,(await c.PostAsJsonAsync(SaveUrl(result.ExtractionId.ToString(),true),WorkspaceFactory.Request(note))).StatusCode);Assert.NotNull(await db.Json());Assert.Equal(1,f.Azure.Calls);
    }
    [PostgresFact]
    public async Task ExistingJsonConflict_Concurrency_AndDatabaseFailure_DoNotOverwriteOrLoseDownload()
    {
        await using var db=new Stage20Clone();await db.Initialize();using var f=db.Factory();using var c=f.AuthorizedClient();await WorkspaceFactory.Csrf(c);var note=await Stage20Clone.Load(c);var result=await Extract(f,c,note);
        Assert.Equal("Saved",result.HospitalSave!.Status);
        var concurrent=await Task.WhenAll(Enumerable.Range(0,3).Select(_=>Extract(f,c,note)));
        Assert.All(concurrent, repeat=>Assert.Equal("AlreadySaved",repeat.HospitalSave!.Status));
        await db.Execute($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET ai_extraction_fields='{{\"different\":true}}' WHERE id='1'");
        var conflict=await Extract(f,c,note);Assert.Equal("SaveConflict",conflict.HospitalSave!.Status);Assert.True((await db.Json())!.Value.GetProperty("different").GetBoolean());
        f.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["ConnectionStrings:HospitalWriteBack"]="Host=127.0.0.1;Port=1;Database=offline;Username=offline;Timeout=1";
        using var download=await c.PostAsJsonAsync(SaveUrl(result.ExtractionId.ToString(),true),WorkspaceFactory.Request(note));Assert.True(download.IsSuccessStatusCode);Assert.Equal("DatabaseUnavailable",(await Extract(f,c,note)).HospitalSave!.Status);Assert.Equal(1,f.Azure.Calls);
    }
    [PostgresFact]
    public async Task TriggerMutation_RollsBack_SourceAndJson_AndWriterCannotEditMessage()
    {
        await using var db=new Stage20Clone();await db.Initialize();using var f=db.Factory();using var c=f.AuthorizedClient();await WorkspaceFactory.Csrf(c);var note=await Stage20Clone.Load(c);
        await db.Execute($$"""
            CREATE FUNCTION "{{db.Schema}}".mutate() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN NEW.updateddate=NEW.updateddate+interval '1 second'; RETURN NEW; END $$;
            CREATE TRIGGER bad_metadata BEFORE UPDATE ON "{{db.Schema}}".opemrnotes_nlp FOR EACH ROW EXECUTE FUNCTION "{{db.Schema}}".mutate();
            """);
        var result=await Extract(f,c,note);Assert.Equal("SaveConflict",result.HospitalSave!.Status);Assert.Null(await db.Json());Assert.Equal(note.SourceVersion,(await Stage20Clone.Load(c)).SourceVersion);
        await using var shared=new NpgsqlConnection(db.RoleConnection);await shared.OpenAsync();await using var denied=new NpgsqlCommand($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET message='bad' WHERE id='1'",shared);Assert.Equal("42501",(await Assert.ThrowsAsync<PostgresException>(()=>denied.ExecuteNonQueryAsync())).SqlState);
    }
    [PostgresFact]
    public async Task AllFivePopulatedCategories_SaveSecondNoteOnly_AndTimestampOnlyChangeRejectsStaleVersion()
    {
        await using var db=new Stage20Clone();await db.Initialize();using var f=db.Factory();using var c=f.AuthorizedClient();await WorkspaceFactory.Csrf(c);var note=await Stage20Clone.Load(c,"2");
        var candidate=Stage19ExportTests.Candidate();candidate=candidate with {FollowUps=[new("Review after one week.","after one week",null,[],null,false,null,new("Review after one week.",1))]};f.Azure.CandidateOverride=candidate;
        using var extracted=await c.PostAsJsonAsync(WorkspaceFactory.Base+"/extract",WorkspaceFactory.Request(note));Assert.True(extracted.IsSuccessStatusCode,await extracted.Content.ReadAsStringAsync());var result=(await extracted.Content.ReadFromJsonAsync<WorkspaceResult>())!;
        using var saved=await c.PostAsJsonAsync(SaveUrl(result.ExtractionId.ToString(),true),WorkspaceFactory.Request(note));Assert.Equal("Saved",result.HospitalSave!.Status);
        var json=(await db.Json("2"))!.Value;foreach(string category in new[]{"medications","investigations","followUps","careAdvice","otherRecommendations"})Assert.True(json.GetProperty(category).GetArrayLength()>0);Assert.Null(await db.Json("1"));
        // Content identity survives a writeback timestamp change, but an in-flight save must still
        // reject a timestamp changed since that save's source snapshot was loaded.
        var savedNote=(await f.Services.GetRequiredService<IRecommendationSource>().Load(SyntheticRecommendations.Subject,"SYN-UHID-20","SYN-OP-20","2",default))!;
        var persisted=(await f.Services.GetRequiredService<IExtractionRepository>().GetPersistedExportAsync(result.ExtractionId.ToString()))!;
        var canonical=ClinicalExportProjection.Build(persisted,savedNote.Recommendations,DateTimeOffset.UtcNow);
        await db.Execute($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET updateddate=updateddate+interval '1 second' WHERE id='2'");
        var stale=await f.Services.GetRequiredService<IClinicalExtractionWriteBackService>().Save(SyntheticRecommendations.Subject,savedNote,canonical,default);
        Assert.Equal("SourceChanged",stale.Receipt.Status);Assert.False(stale.Receipt.Committed);
        Assert.True(JsonElement.DeepEquals(json,(await db.Json("2"))!.Value));Assert.Equal(1,f.Azure.Calls);
    }
    [PostgresFact]
    public async Task MappingAndApprovalGates_AndWrongTargetStore_FailClosed()
    {
        await using var db=new Stage20Clone();await db.Initialize();await using var other=new Stage20Clone();await other.Initialize();using var f=db.Factory();using var c=f.AuthorizedClient();await WorkspaceFactory.Csrf(c);var note=await Stage20Clone.Load(c);
        using(var otherFactory=other.Factory())using(var otherClient=otherFactory.AuthorizedClient()) {
            var otherNote=await Stage20Clone.Load(otherClient);Assert.Equal(note.SourceHash,otherNote.SourceHash);Assert.NotEqual(note.SourceVersion,otherNote.SourceVersion);
        }
        var config=f.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();config["ClinicalWorkspace:WriteBack:DbaApprovalReference"]="";
        Assert.Equal("Disabled",(await Extract(f,c,note)).HospitalSave!.Status);
        config["ClinicalWorkspace:WriteBack:DbaApprovalReference"]="OFFLINE";config["ConnectionStrings:HospitalWriteBack"]=other.RoleConnection;config["ClinicalWorkspace:WriteBack:ExpectedWriteRole"]=other.Role;
        Assert.Equal("Unauthorized",(await Extract(f,c,note)).HospitalSave!.Status);Assert.Null(await db.Json());Assert.Null(await other.Json());
        config["ClinicalWorkspace:Ehis:MappingApproved"]="false";using var unapproved=await c.GetAsync(WorkspaceFactory.Base+"/patients?uhid=SYN-UHID-20");Assert.Equal(HttpStatusCode.ServiceUnavailable,unapproved.StatusCode);Assert.Equal(1,f.Azure.Calls);
    }
    [PostgresFact]
    public async Task DatabaseExceptionContainingClinicalPayload_IsRedactedFromReceiptAndLogs_AndRolledBack()
    {
        await using var db=new Stage20Clone();await db.Initialize();using var f=db.Factory();var logs=new CapturedLogs();
        using var logged=f.WithWebHostBuilder(b=>b.ConfigureLogging(l=>l.AddProvider(logs)));using var c=logged.CreateClient();
        c.DefaultRequestHeaders.Add("X-Test-Subject",SyntheticRecommendations.Subject.ToString());await WorkspaceFactory.Csrf(c);
        var note=await Stage20Clone.Load(c);logs.Entries.Clear();
        await db.Execute($$"""
            CREATE FUNCTION "{{db.Schema}}".sensitive_error() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
              RAISE EXCEPTION USING MESSAGE='SYNTHETIC-PHI-TRIGGER '||NEW.message||NEW.ai_extraction_fields::text;
            END $$;
            CREATE TRIGGER sensitive_failure BEFORE UPDATE ON "{{db.Schema}}".opemrnotes_nlp FOR EACH ROW EXECUTE FUNCTION "{{db.Schema}}".sensitive_error();
            """);
        var result=await Extract(f,c,note);
        Assert.Equal("DatabaseUnavailable",result.HospitalSave!.Status);var receipt=result.HospitalSave.Detail;
        Assert.DoesNotContain("SYNTHETIC-PHI-TRIGGER",receipt);Assert.DoesNotContain(note.Recommendations,receipt);
        var captured=string.Join('\n',logs.Entries);Assert.DoesNotContain("SYNTHETIC-PHI-TRIGGER",captured);Assert.DoesNotContain(note.Recommendations,captured);
        Assert.DoesNotContain("\"otherRecommendations\"",captured);Assert.Null(await db.Json());Assert.Equal(note.SourceVersion,(await Stage20Clone.Load(c)).SourceVersion);
        logs.Entries.Clear();
        await db.Execute($$"""
            CREATE OR REPLACE PROCEDURE "{{db.Schema}}".sp_get_opemrnotes_nlp(IN chosen_op varchar(50),INOUT note_cursor refcursor)
            LANGUAGE plpgsql AS $$ BEGIN
              RAISE EXCEPTION USING MESSAGE='SYNTHETIC-PHI-PROCEDURE '||(SELECT message FROM "{{db.Schema}}".opemrnotes_nlp WHERE id='1');
            END $$;
            """);
        using var sourceError=await c.GetAsync(WorkspaceFactory.Base+"/recommendations?uhid=SYN-UHID-20&opNumber=SYN-OP-20&opNoteId=1");
        Assert.Equal(HttpStatusCode.ServiceUnavailable,sourceError.StatusCode);
        Assert.DoesNotContain("SYNTHETIC-PHI-PROCEDURE",await sourceError.Content.ReadAsStringAsync());Assert.DoesNotContain(note.Recommendations,await sourceError.Content.ReadAsStringAsync());
        captured=string.Join('\n',logs.Entries);Assert.DoesNotContain("SYNTHETIC-PHI-PROCEDURE",captured);Assert.DoesNotContain(note.Recommendations,captured);
    }
    [PostgresFact]
    public async Task ProposedAdditiveMigration_SyntheticSchemaOnly_IsIdempotent_PreservesSource_RejectsIncompatibleColumn()
    {
        await using var db=new Stage20Clone();await db.Initialize();var before=await db.MessageBytes();
        string path=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","..","..","..","db","hospital-proposals","STAGE20__extraction_json_PROPOSED_DO_NOT_AUTO_RUN.sql"));
        string sql=(await File.ReadAllTextAsync(path)).Replace("ehis.opemrnotes_nlp",$"\"{db.Schema}\".opemrnotes_nlp",StringComparison.Ordinal).Replace("table_schema='ehis'",$"table_schema='{db.Schema}'",StringComparison.Ordinal);
        Assert.DoesNotContain("ehis.",sql);Assert.DoesNotContain("table_schema='ehis'",sql);
        await db.Execute(sql);await db.Execute(sql);Assert.Null(await db.Json());Assert.Equal(before,await db.MessageBytes());
        await db.Execute($"ALTER TABLE \"{db.Schema}\".opemrnotes_nlp ALTER COLUMN extraction_json TYPE text USING extraction_json::text");
        var error=await Assert.ThrowsAsync<PostgresException>(()=>db.Execute(sql));Assert.Equal("P0001",error.SqlState);Assert.Equal(before,await db.MessageBytes());
        await using var c=new NpgsqlConnection(db.ApolloConnection);await c.OpenAsync();await using var column=new NpgsqlCommand("SELECT udt_name FROM information_schema.columns WHERE table_schema=@schema AND table_name='opemrnotes_nlp' AND column_name='extraction_json'",c);
        column.Parameters.AddWithValue("schema",db.Schema);Assert.Equal("text",await column.ExecuteScalarAsync());
    }
}
