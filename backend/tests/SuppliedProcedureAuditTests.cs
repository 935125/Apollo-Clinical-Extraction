using System.Net.Http.Json;
using System.Text.Json;
using Apollo.Backend.Emr;
using Apollo.Backend.Exports;
using Apollo.Backend.Storage;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Apollo.Backend.Tests;

public class SuppliedProcedureAuditTests
{
    internal static async Task<WorkspaceFactory> Configure(Stage20Clone db,bool single=false)
    {
        // The supplied bodies, with ONLY the fixture schema substituted. No ORDER BY is added.
        await db.Execute($$"""
            DROP PROCEDURE "{{db.Schema}}".sp_get_opemrnotes_nlp(varchar,refcursor);
            CREATE PROCEDURE "{{db.Schema}}".sp_get_opemrnotes_nlp(IN p_opnumber varchar(50), INOUT p_cursor refcursor DEFAULT 'opemrnotes_nlp_cursor')
            LANGUAGE plpgsql AS $body$ BEGIN
                OPEN p_cursor FOR SELECT id,opnumber,message,createddate,updateddate
                FROM "{{db.Schema}}".opemrnotes_nlp WHERE opnumber=p_opnumber;
            END; $body$;
            REVOKE ALL ON PROCEDURE "{{db.Schema}}".sp_get_opemrnotes_nlp(varchar,refcursor) FROM PUBLIC;
            GRANT EXECUTE ON PROCEDURE "{{db.Schema}}".sp_get_opemrnotes_nlp(varchar,refcursor) TO "{{db.Role}}";
            CREATE PROCEDURE "{{db.Schema}}".sp_update_opemrnotes_nlp_ai_extraction(IN p_opnumber varchar(50),IN p_ai_extraction_fields jsonb)
            LANGUAGE plpgsql AS $body$ DECLARE v_rowcount int; BEGIN
                UPDATE "{{db.Schema}}".opemrnotes_nlp SET ai_extraction_fields=p_ai_extraction_fields,updateddate=CURRENT_TIMESTAMP WHERE opnumber=p_opnumber;
                GET DIAGNOSTICS v_rowcount=ROW_COUNT;
                IF v_rowcount=0 THEN RAISE NOTICE 'No rows found in ehis.Opemrnotes_nlp for opnumber = %',p_opnumber;
                ELSE RAISE NOTICE '% row(s) updated for opnumber = %',v_rowcount,p_opnumber; END IF;
            END; $body$;
            GRANT UPDATE(updateddate) ON "{{db.Schema}}".opemrnotes_nlp TO "{{db.Role}}";
            """);
        if(single)await db.Execute($"DELETE FROM \"{db.Schema}\".opemrnotes_nlp WHERE id='2'");
        await using var c=new NpgsqlConnection(db.ApolloConnection);await c.OpenAsync();
        await using var cmd=new NpgsqlCommand("SELECT encode(sha256(convert_to(pg_get_functiondef(p.oid),'UTF8')),'hex') FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname=@schema AND p.proname=@name",c);
        cmd.Parameters.AddWithValue("schema",db.Schema);cmd.Parameters.AddWithValue("name",EhisClinicalExtractionStoredProcedureWriter.SuppliedV1Name);
        var factory=db.Factory();
        factory.ExtraConfiguration["ClinicalWorkspace:WriteBack:Procedure"]=EhisClinicalExtractionStoredProcedureWriter.SuppliedV1Name;
        factory.ExtraConfiguration["ClinicalWorkspace:WriteBack:SingleRowWriteBackApproved"]="true";
        factory.ExtraConfiguration["ClinicalWorkspace:WriteBack:ApprovedDefinitionSha256"]=(string)(await cmd.ExecuteScalarAsync())!;
        factory.Azure.CandidateOverride=Stage19ExportTests.Candidate();
        return factory;
    }
    private static async Task<WorkspaceResult> Extract(HttpClient client,RecommendationSnapshot note)
    {
        using var response=await client.PostAsJsonAsync(WorkspaceFactory.Base+"/extract",WorkspaceFactory.Request(note));
        Assert.True(response.IsSuccessStatusCode,await response.Content.ReadAsStringAsync());return (await response.Content.ReadFromJsonAsync<WorkspaceResult>())!;
    }
    private static async Task<ClinicalExportDocument> Document(WorkspaceFactory factory,RecommendationSnapshot note,Guid id)
    {
        var saved=await factory.Services.GetRequiredService<IExtractionRepository>().GetPersistedExportAsync(id.ToString());
        return ClinicalExportProjection.Build(saved!,note.Recommendations,DateTimeOffset.UtcNow);
    }
    [PostgresFact]
    public async Task ExactSuppliedRetrievalHandlesZeroMultipleAndConcurrentCursorCalls()
    {
        await using var db=new Stage20Clone();await db.Initialize();using var f=await Configure(db);using var c=f.AuthorizedClient();
        var results=await Task.WhenAll(Enumerable.Range(0,8).Select(i=>Stage20Clone.Load(c,i%2==0?"1":"2")));
        Assert.Equal(4,results.Count(r=>r.OpNoteId=="1"));Assert.Equal(4,results.Count(r=>r.OpNoteId=="2"));
        await db.Execute($"INSERT INTO \"{db.Schema}\".assignments SELECT subject_id,uhid,'000-NO-ROW','404',visit_date FROM \"{db.Schema}\".assignments WHERE opnote_id='1'");
        Assert.Null(await f.Services.GetRequiredService<IRecommendationSource>().Load(SyntheticRecommendations.Subject,"SYN-UHID-20","000-NO-ROW","404",default));
        Assert.Null(await f.Services.GetRequiredService<IRecommendationSource>().Load(Guid.NewGuid(),"SYN-UHID-20","SYN-OP-20","1",default));
    }
    [PostgresFact]
    public async Task LegacyApprovalCannotEnableOpWideWrites_ForDifferingOrIdenticalMessages()
    {
        await using var db=new Stage20Clone();await db.Initialize();using var f=await Configure(db);using var c=f.AuthorizedClient();await WorkspaceFactory.Csrf(c);
        var note=await Stage20Clone.Load(c);var result=await Extract(c,note);
        Assert.Equal("Disabled",result.HospitalSave!.Status);Assert.Contains(EhisClinicalExtractionStoredProcedureWriter.Name,result.HospitalSave.Detail);
        Assert.Equal(note.Identity(),result.Extraction!.ModelMetadata.SourceIdentity);Assert.Null(await db.Json());Assert.Null(await db.Json("2"));
        await db.Execute($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET message=(SELECT message FROM \"{db.Schema}\".opemrnotes_nlp WHERE id='1') WHERE id='2'");
        var same=await Extract(c,note);Assert.Equal("Disabled",same.HospitalSave!.Status);Assert.Equal(1,f.Azure.Calls);
        Assert.Null(await db.Json());Assert.Null(await db.Json("2"));
    }
    [PostgresFact]
    public async Task LegacyApprovalCannotEnableOpWideWrites_EvenWithOnlyOneRow()
    {
        await using var db=new Stage20Clone();await db.Initialize();using var f=await Configure(db,true);
        await db.Execute($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET opnumber='0007-A/BC' WHERE id='1'; UPDATE \"{db.Schema}\".assignments SET opnumber='0007-A/BC' WHERE opnote_id='1'");
        using var c=f.AuthorizedClient();await WorkspaceFactory.Csrf(c);var before=await Stage20Clone.Load(c,op:"0007-A/BC");
        var first=await Extract(c,before);Assert.Equal("Disabled",first.HospitalSave!.Status);Assert.False(first.HospitalSave.Committed);
        Assert.Null(await db.Json());
        var after=await Stage20Clone.Load(c,op:"0007-A/BC");Assert.Equal(before.Identity(),after.Identity());Assert.Equal(before.SourceUpdatedAt,after.SourceUpdatedAt);
        var replay=await Extract(c,after);Assert.Equal("Disabled",replay.HospitalSave!.Status);Assert.Equal(first.ExtractionId,replay.ExtractionId);Assert.Equal(1,f.Azure.Calls);
        Assert.Null(await db.Json("3"));
    }
    [PostgresFact]
    public async Task StaleSourceZeroRowsAndExistingJsonAreNeverOverwritten()
    {
        await using var db=new Stage20Clone();await db.Initialize();using var f=db.Factory();
        f.Azure.CandidateOverride=Stage19ExportTests.Candidate();
        // Obtain a valid persisted extraction without allowing the initial automatic save.
        f.ExtraConfiguration["ClinicalWorkspace:WriteBack:Enabled"]="false";
        using var c=f.AuthorizedClient();await WorkspaceFactory.Csrf(c);
        var note=(await f.Services.GetRequiredService<IRecommendationSource>().Load(SyntheticRecommendations.Subject,"SYN-UHID-20","SYN-OP-20","1",default))!;var result=await Extract(c,note);var doc=await Document(f,note,result.ExtractionId);
        f.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["ClinicalWorkspace:WriteBack:Enabled"]="true";
        var writer=f.Services.GetRequiredService<IClinicalExtractionWriteBackService>();
        foreach(string existing in new[]{"null","{}","[]","42","{\"exportMetadata\":1}","{\"previous\":true}"})
        {
            await db.Execute($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET ai_extraction_fields='{existing}'::jsonb WHERE id='1'");
            Assert.Equal("SaveConflict",(await writer.Save(SyntheticRecommendations.Subject,note,doc,default)).Receipt.Status);
            Assert.Equal(existing,(await db.Json())!.Value.GetRawText().Replace(" ",""));
        }
        await db.Execute($"UPDATE \"{db.Schema}\".opemrnotes_nlp SET ai_extraction_fields=NULL,message='Changed synthetic source.' WHERE id='1'");
        Assert.Equal("SourceChanged",(await writer.Save(SyntheticRecommendations.Subject,note,doc,default)).Receipt.Status);
        await db.Execute($"DELETE FROM \"{db.Schema}\".opemrnotes_nlp WHERE id='1'");
        Assert.Equal("Unauthorized",(await writer.Save(SyntheticRecommendations.Subject,note,doc,default)).Receipt.Status);
    }
    private sealed class CorruptingWriter : IEhisClinicalExtractionStoredProcedureWriter
    {
        public async Task<(string Status,int Rows)> Execute(NpgsqlConnection c,NpgsqlTransaction tx,string schema,Guid subject,RecommendationSnapshot source,JsonElement json,CancellationToken ct)
        {
            await using var cmd=new NpgsqlCommand($"UPDATE {schema}.opemrnotes_nlp SET ai_extraction_fields='{{}}'::jsonb WHERE opnumber=@op",c,tx);
            cmd.Parameters.AddWithValue("op",source.OpNumber);await cmd.ExecuteNonQueryAsync(ct);return("Saved",1);
        }
    }
    private sealed class WrongReceiptWriter(IEhisClinicalExtractionStoredProcedureWriter approved) : IEhisClinicalExtractionStoredProcedureWriter
    {
        public async Task<(string Status,int Rows)> Execute(NpgsqlConnection c,NpgsqlTransaction tx,string schema,Guid subject,RecommendationSnapshot source,JsonElement json,CancellationToken ct)
        {
            Assert.Equal(("Saved",1),await approved.Execute(c,tx,schema,subject,source,json,ct));
            return ("Saved",0); // Successful authorized DML followed by a mismatched receipt must roll back.
        }
    }
    [PostgresFact]
    public async Task MismatchedReadbackRollsBackAndConcurrentSavesCannotOverwrite()
    {
        await using var db=new Stage20Clone();await db.Initialize();using var f=db.Factory();
        f.Azure.CandidateOverride=Stage19ExportTests.Candidate();
        f.ExtraConfiguration["ClinicalWorkspace:WriteBack:Enabled"]="false";
        using var c=f.AuthorizedClient();await WorkspaceFactory.Csrf(c);
        var note=(await f.Services.GetRequiredService<IRecommendationSource>().Load(SyntheticRecommendations.Subject,"SYN-UHID-20","SYN-OP-20","1",default))!;
        var result=await Extract(c,note);var document=await Document(f,note,result.ExtractionId);
        var config=f.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();config["ClinicalWorkspace:WriteBack:Enabled"]="true";
        var corrupt=new ClinicalExtractionWriteBackService(config,new CorruptingWriter());
        // The database now prevents the old direct-corruption adapter before read-back can occur.
        Assert.Equal("Unauthorized",(await corrupt.Save(SyntheticRecommendations.Subject,note,document,default)).Receipt.Status);Assert.Null(await db.Json());
        var mismatch=new ClinicalExtractionWriteBackService(config,new WrongReceiptWriter(new EhisClinicalExtractionStoredProcedureWriter(config)));
        Assert.Equal("SaveConflict",(await mismatch.Save(SyntheticRecommendations.Subject,note,document,default)).Receipt.Status);Assert.Null(await db.Json());
        var writer=f.Services.GetRequiredService<IClinicalExtractionWriteBackService>();
        var concurrent=await Task.WhenAll(writer.Save(SyntheticRecommendations.Subject,note,document,default),writer.Save(SyntheticRecommendations.Subject,note,document,default));
        Assert.Contains(concurrent,r=>r.Receipt.Status=="Saved");Assert.All(concurrent,r=>Assert.Contains(r.Receipt.Status,new[]{"Saved","AlreadySaved","SourceChanged"}));
        Assert.Equal("Unauthorized",(await writer.Save(Guid.NewGuid(),note,document,default)).Receipt.Status);
        Assert.NotNull(await db.Json());Assert.Equal(1,f.Azure.Calls);
    }
    [PostgresFact]
    public async Task ReadProcedureCannotSubstituteFabricatedClinicalText()
    {
        await using var db=new Stage20Clone();await db.Initialize();using var f=await Configure(db);using var c=f.AuthorizedClient();
        await db.Execute($$"""
            CREATE OR REPLACE PROCEDURE "{{db.Schema}}".sp_get_opemrnotes_nlp(IN p_opnumber varchar(50),INOUT p_cursor refcursor DEFAULT 'opemrnotes_nlp_cursor')
            LANGUAGE plpgsql AS $body$ BEGIN OPEN p_cursor FOR SELECT id,opnumber,'fabricated clinical source'::text AS message,createddate,updateddate
            FROM "{{db.Schema}}".opemrnotes_nlp WHERE opnumber=p_opnumber; END; $body$;
            """);
        var error=await Assert.ThrowsAsync<Apollo.Backend.Clinical.ClinicalExtractionException>(()=>f.Services.GetRequiredService<IRecommendationSource>().Load(SyntheticRecommendations.Subject,"SYN-UHID-20","SYN-OP-20","1",default));
        Assert.Equal("EHIS_SOURCE_NOT_VERIFIED",error.Code);Assert.Equal(0,f.Azure.Calls);
    }
}
