using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Apollo.Backend.Clinical;
using Apollo.Backend.Emr;
using Apollo.Backend.Exports;
using Apollo.Backend.Models;
using Apollo.Backend.Storage;
using Apollo.Backend.Workspace;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Apollo.Backend.Tests;

public sealed class Stage19ExportTests
{
    public const string Note = "SYNTHETIC DEVELOPMENT RECORD - NOT A REAL PATIENT.\n\nMRI LS spine report reviewed.\nContinue physiotherapy and regular back exercises.\nContinue GABAPIN 300 mg twice daily for one month.\nLeft S1 root block to be considered if leg pain persists.\nDo not lift weights for three months.";
    public static RecommendationSnapshot Source(string text = Note) => new("SYN-STAGE19-001","SYN-STAGE19-OP1","SYN-STAGE19-NOTE1",new DateTimeOffset(2026,12,1,6,0,0,TimeSpan.Zero),text,EmrHash.Text(text),EmrHash.Text(text));
    public static ClinicalCandidate Candidate() => new([
        new("GABAPIN","300 mg",null,null,null,"twice daily","one month",null,null,"continue","current_medication",new("Continue GABAPIN 300 mg twice daily for one month.",1))
    ], [new("MRI LS spine",null,null,"historical","unknown",new("MRI LS spine report reviewed.",1))], [],[
        new("exercise","Continue physiotherapy",null,null,null,null,new("Continue physiotherapy and regular back exercises.",1)),
        new("exercise","regular back exercises",null,null,null,null,new("Continue physiotherapy and regular back exercises.",1)),
        new("precautions","Do not lift weights for three months.",null,"three months",null,null,new("Do not lift weights for three months.",1))
    ], [new("Left S1 root block to be considered if leg pain persists.","procedure_advice",null,"if leg pain persists",new("Left S1 root block to be considered if leg pain persists.",1))]);
    public static ClinicalExtractionResponse Saved(RecommendationSnapshot? source = null)
    {
        source ??= Source();
        var response = new ClinicalResultValidator().MapResilient(Candidate(),source.Recommendations,"offline-synthetic-stage19");
        return response with { ExtractionId=ClinicalWorkspaceEndpoints.ExecutionId(source).ToString("D"),Saved=true,NoteText=source.Recommendations,
            ModelMetadata=response.ModelMetadata with { Provider="foundry",FinalExecutedProvider="MicrosoftFoundry",Model="offline-test-model",AzureDeployment="offline-test-deployment",InferenceExecuted=true,
                SourceIdentity=new(source.Uhid,source.OpNumber,source.OpNoteId,source.SourceHash,source.SourceVersion) } };
    }
    public static ClinicalExportDocument Projection(ClinicalExtractionResponse? response = null, string source = Note)
    {
        response ??= Saved();
        return ClinicalExportProjection.Build(new(response,JsonSerializer.SerializeToElement(response,ClinicalExportProjection.Json),[]),source,new DateTimeOffset(2026,12,1,7,0,0,TimeSpan.Zero));
    }
    public static string Url(RecommendationSnapshot source,string id,string format) => WorkspaceFactory.Base+"/export?"+string.Join("&",new Dictionary<string,string> {
        ["extractionId"]=id,["format"]=format,["uhid"]=source.Uhid,["opNumber"]=source.OpNumber,["opNoteId"]=source.OpNoteId,["sourceHash"]=source.SourceHash,["sourceVersion"]=source.SourceVersion
    }.Select(p=>Uri.EscapeDataString(p.Key)+"="+Uri.EscapeDataString(p.Value)));

    [Fact]
    public void MandatoryNote_ValidatorAndAllFormats_PreserveSixFactsAndSafeClinicalMeaning()
    {
        var projection=Projection();
        Assert.Single(projection.Medications);Assert.Single(projection.Investigations);Assert.Empty(projection.FollowUps!);Assert.Equal(3,projection.CareAdvice!.Count);Assert.Single(projection.OtherRecommendations!);
        Assert.Equal(300m,projection.Medications[0].Strength!.Value);Assert.Null(projection.Medications[0].Dose);Assert.Null(projection.Medications[0].Route);
        Assert.Equal("one month",projection.Medications[0].Duration!.Text);Assert.Equal("current_medication",projection.Medications[0].AssertionStatus);
        Assert.Equal("report_reviewed",projection.Investigations[0].OrderIntent);Assert.Null(projection.Investigations[0].Result);
        Assert.Equal("historical",projection.Investigations[0].AssertionStatus);
        Assert.Equal("if leg pain persists",projection.OtherRecommendations![0].Condition);
        Assert.All(projection.Entities,e=> { Assert.True(e.Evidence.SourceGrounded); Assert.Equal(e.Evidence.Quote,Note[e.Evidence.StartChar!.Value..e.Evidence.EndChar!.Value]); });
        foreach(var format in new[]{"json","fhir","csv"}) Assert.NotEmpty(ClinicalExportFormats.Render(projection,format).Bytes);
        var fhir=JsonNode.Parse(ClinicalExportFormats.Render(projection,"fhir").Bytes)!;
        string[] types=fhir["entry"]!.AsArray().Select(e=>e!["resource"]!["resourceType"]!.GetValue<string>()).ToArray();
        Assert.Contains("MedicationStatement",types);Assert.Contains("DiagnosticReport",types);Assert.DoesNotContain("ServiceRequest",types);Assert.DoesNotContain("Observation",types);Assert.DoesNotContain("Procedure",types);Assert.DoesNotContain("MedicationRequest",types);
        var csv=ParseCsv(ClinicalExportFormats.Render(projection,"csv").Bytes);Assert.Equal(7,csv.Count);
        Assert.Equal(projection.Entities.Select(e=>e.Id).Order(),csv.Skip(1).Select(r=>r[5]).Order());
        foreach(var row in csv.Skip(1)) { var entity=JsonSerializer.Deserialize<ExportEntity>(row[23],ClinicalExportProjection.Json)!;Assert.Equal(row[5],entity.Id);Assert.Equal(row[15],entity.AssertionStatus);Assert.Equal(row[17],entity.Evidence.Quote); }
    }
    [Fact]
    public void JsonSchema_RejectsWrongTypesMissingPropertiesWrongVersionAndInvalidEvidence()
    {
        var baseline=JsonSerializer.SerializeToNode(Projection(),ClinicalExportProjection.Json)!;
        foreach(Action<JsonNode> change in new Action<JsonNode>[] {
            n=>n.AsObject().Remove("source"),n=>n["schemaVersion"]="bad",n=>n["medications"]![0]!["strength"]!["value"]="300",
            n=>n["medications"]![0]!["evidence"]!["startChar"]=-1,n=>n["extraction"]!["verificationStatus"]="approved", n=>n["unknown"]=true
        }) { var bad=baseline.DeepClone(); change(bad); Assert.Throws<InvalidOperationException>(()=>ClinicalExportFormats.ValidateJson(bad)); }
    }
    [Fact]
    public void StableIdentities_IgnoreRowOrdering_KeepDuplicateNamesAndMultipleRegimenAttributes()
    {
        var saved=Saved(); var m=saved.Medications[0];
        var context=new ClinicalEntityContextDto("continued","current","plan",m.Evidence.Start!.Value,m.Evidence.End!.Value,"test",null,"confirmed",[],AdministrationComponents:[new(1,"initial","0.125","mg/kg",null,"twice daily",null,m.Evidence),new(2,"maintenance","0.0625","mg/kg",null,null,null,m.Evidence)]);
        var one=m with { Dose="0.125 mg/kg",Provenance=new("LLM_EXTRACTED","foundry",ClinicalContext:context) };
        var two=m with { Strength="0.1%" };
        var a=Projection(saved with { Medications=[one,two] });var b=Projection(saved with { Medications=[two,one] });
        Assert.Equal(a.Medications.Select(e=>e.Id),b.Medications.Select(e=>e.Id));Assert.Equal(2,a.Medications.Count);
        Assert.Equal(2,a.Medications.Single(e=>e.Dose!=null).PersistedAttributes.GetProperty("provenance").GetProperty("clinicalContext").GetProperty("administrationComponents").GetArrayLength());
        var duplicate=Projection(saved with { Medications=[m,m] });Assert.Equal(2,duplicate.Medications.Select(e=>e.Id).Distinct().Count());Assert.Contains(duplicate.Validation.Findings,x=>x.Contains("duplicates"));
    }
    [Theory]
    [InlineData("0.125 mg/kg","0.125","mg/kg")]
    [InlineData("12.3456789 mg/m²","12.3456789","mg/m²")]
    [InlineData("0.1%","0.1","%")]
    [InlineData("10 mg/mL","10","mg/mL")]
    [InlineData("50 µg","50","µg")]
    public void NumericPrecisionAndUnits_AreInvariantAndNeverConverted(string text,string number,string unit)
    {
        var prior=CultureInfo.CurrentCulture;try { CultureInfo.CurrentCulture=new("fr-FR");var q=ClinicalExportProjection.Quantity(text)!;Assert.Equal(decimal.Parse(number,CultureInfo.InvariantCulture),q.Value);Assert.Equal(unit,q.Unit);Assert.Equal(text,q.SourceText); } finally { CultureInfo.CurrentCulture=prior; }
    }
    [Theory]
    [InlineData("125 mg/5 mL")][InlineData("5 mg then 2.5 mg")][InlineData("AUC 5")][InlineData("one month")][InlineData("0.1234567890123456789012345678901 mg")]
    public void CompositeOrNonQuantitativeText_IsRetainedWithoutGuessing(string text) { var q=ClinicalExportProjection.Quantity(text)!;Assert.Null(q.Value);Assert.Equal(text,q.SourceText); }
    [Fact]
    public void SeparateDocumentedDoseUnits_AreRetainedWithoutBorrowingProductStrength()
    {
        var saved=Saved();var m=saved.Medications[0] with { Dose="85",DoseUnit="mg/m²",Strength="300 mg" };
        var document=Projection(saved with { Medications=[m] });Assert.Equal("mg/m²",document.Medications[0].Dose!.Unit);Assert.Equal(85,document.Medications[0].Dose!.Value);Assert.Equal(300,document.Medications[0].Strength!.Value);
    }
    [Fact]
    public void LegacyAndEmpty_AreDistinctAcrossJsonFhirCsv()
    {
        var saved=Saved() with { Medications=[],Investigations=[],FollowUps=null,CareAdvice=null,OtherRecommendations=null,RecommendationCoverage=null };
        var legacy=Projection(saved);Assert.Null(legacy.FollowUps);Assert.Null(legacy.Completeness.CategoryCounts["otherRecommendations"]);Assert.Equal("legacy_limited",legacy.Completeness.Status);
        foreach(var format in new[]{"json","fhir","csv"}) Assert.NotEmpty(ClinicalExportFormats.Render(legacy,format).Bytes);
        var rows=ParseCsv(ClinicalExportFormats.Csv(legacy));Assert.Equal("export_metadata",rows[1][22]);Assert.Contains("not captured",rows[1][24]);Assert.Equal("",rows[1][4]);
        var empty=Projection(saved with { FollowUps=[],CareAdvice=[],OtherRecommendations=[] });Assert.Empty(empty.FollowUps!);Assert.Equal(0,empty.Completeness.CategoryCounts["otherRecommendations"]);
    }
    [Fact]
    public void MissingEvidenceAndPartialVerification_AreExplicitNeverRepaired()
    {
        var saved=Saved();var m=saved.Medications[0] with { Evidence=new("unavailable",false,null,null) };
        var document=Projection(saved with { Medications=[m] });Assert.Equal("partially_verified",document.Extraction.VerificationStatus);Assert.Equal("requires_review",document.Medications[0].VerificationStatus);Assert.Null(document.Medications[0].Evidence.StartChar);
        Assert.NotEmpty(ClinicalExportFormats.Render(document,"fhir").Bytes);Assert.True(document.Validation.RequiresClinicalReview);
    }
    [Theory]
    [InlineData("=HYPERLINK(\"bad\")")][InlineData("  +SUM(1,2)")][InlineData("-1+1")][InlineData("@SUM(1,2)")][InlineData("\t=cmd")][InlineData("\r=cmd")]
    public void CsvFormulaInjection_IsEscapedWithoutLosingOriginalCanonicalData(string text)
    {
        var saved=Saved();var m=saved.Medications[0] with { Name=text,Instructions="Unicode तमिल தமிழ் 😀, \"quoted\"\r\nsecond line" };
        var document=Projection(saved with { Medications=[m] });var rows=ParseCsv(ClinicalExportFormats.Csv(document));
        Assert.StartsWith("'",rows[1][6]);Assert.Equal(m.Instructions,rows[1][7]);Assert.Equal(text,JsonSerializer.Deserialize<ExportEntity>(rows[1][23],ClinicalExportProjection.Json)!.Name);
    }
    [Fact]
    public async Task AuthorizedSavedExports_RepeatConcurrent_NoInference_NoMutation_SafeHeadersAndAudit()
    {
        using var factory=new WorkspaceFactory { AllowPartialExport=true };factory.Source.Override=Source();var saved=Saved();await factory.Repository.SaveExtractionAsync(saved.ExtractionId,saved);
        using var client=factory.AuthorizedClient();
        foreach(var format in new[]{"json","fhir","csv"})
        {
            using var response=await client.GetAsync(Url(Source(),saved.ExtractionId,format));Assert.True(response.IsSuccessStatusCode,await response.Content.ReadAsStringAsync());
            Assert.Contains("no-store",response.Headers.CacheControl!.ToString());Assert.Equal("nosniff",response.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Contains(saved.ExtractionId,response.Content.Headers.ContentDisposition!.FileName);Assert.DoesNotContain(Source().Uhid,response.Content.Headers.ContentDisposition!.ToString());
        }
        var responses=await Task.WhenAll(Enumerable.Range(0,3).Select(_=>client.GetAsync(Url(Source(),saved.ExtractionId,"json"))));Assert.All(responses,r=>Assert.Equal(HttpStatusCode.OK,r.StatusCode));foreach(var r in responses) r.Dispose();
        Assert.Equal(0,factory.Azure.Calls);Assert.Equal(0,factory.Local?.Calls ?? 0);Assert.Equal(1,factory.Repository.Saves);
        var audit=Assert.IsType<InMemoryClinicalExportAudit>(factory.Services.GetRequiredService<IClinicalExportAudit>());Assert.Equal(6,audit.Records.Count);
        Assert.Equal(saved.Medications,(await factory.Repository.GetExtractionAsync(saved.ExtractionId))!.Medications);
    }
    [Fact]
    public async Task Authorization_AnonymousWrongSubjectCrossPatientOpNoteIdAndHashAreDenied()
    {
        using var f=new WorkspaceFactory { AllowPartialExport=true };f.Source.Override=Source();var saved=Saved();await f.Repository.SaveExtractionAsync(saved.ExtractionId,saved);
        using var anon=f.CreateClient();Assert.Equal(HttpStatusCode.Unauthorized,(await anon.GetAsync(Url(Source(),saved.ExtractionId,"json"))).StatusCode);
        using var other=f.AuthorizedClient(Guid.NewGuid());Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync(Url(Source(),saved.ExtractionId,"json"))).StatusCode);
        using var c=f.AuthorizedClient();
        foreach(var source in new[]{Source() with { Uhid="SYN-OTHER" },Source() with { OpNumber="SYN-OTHER" },Source() with { OpNoteId="SYN-OTHER" }}) Assert.Equal(HttpStatusCode.NotFound,(await c.GetAsync(Url(source,saved.ExtractionId,"json"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await c.GetAsync(Url(Source(),Guid.NewGuid().ToString(),"json"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await c.GetAsync(Url(Source() with { SourceHash="changed" },saved.ExtractionId,"json"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await c.GetAsync(Url(Source(),saved.ExtractionId,"pdf"))).StatusCode);
        f.Source.Override=Source(Note+"\nChanged source.");Assert.Equal(HttpStatusCode.Conflict,(await c.GetAsync(Url(Source(),saved.ExtractionId,"json"))).StatusCode);Assert.Equal(0,f.Azure.Calls);
    }
    [Fact]
    public async Task PartialPolicyAndExportPermission_FailClosed()
    {
        using var f=new WorkspaceFactory();f.Source.Override=Source();var saved=Saved();saved=saved with { ValidationSummary=saved.ValidationSummary with { HasErrors=true } };await f.Repository.SaveExtractionAsync(saved.ExtractionId,saved);
        using var c=f.AuthorizedClient();Assert.Equal(HttpStatusCode.Conflict,(await c.GetAsync(Url(Source(),saved.ExtractionId,"json"))).StatusCode);
        using var disabled=new WorkspaceFactory { ExportEnabled=false };disabled.Source.Override=Source();await disabled.Repository.SaveExtractionAsync(saved.ExtractionId,saved);using var d=disabled.AuthorizedClient();Assert.Equal(HttpStatusCode.Forbidden,(await d.GetAsync(Url(Source(),saved.ExtractionId,"json"))).StatusCode);
    }
    [PostgresFact]
    public async Task RealPostgres_SnapshotAndLegacyRoundTrips_UnknownFields_Audit_NoExtractionWrites()
    {
        await using var db=new IsolatedDatabase();await db.Initialize();
        using var f=new WorkspaceFactory { DatabaseConnection=db.ConnectionString,AllowPartialExport=true };f.Source.Override=Source();using var c=f.AuthorizedClient();
        var repository=f.Services.GetRequiredService<IExtractionRepository>();var saved=Saved();await repository.SaveExtractionAsync(saved.ExtractionId,saved);
        await using var connection=new NpgsqlConnection(db.ConnectionString);await connection.OpenAsync();
        await using(var update=new NpgsqlCommand("UPDATE extraction_runs SET export_snapshot_json=export_snapshot_json || '{\"futureClinicalField\":{\"precision\":0.0123456789}}'::jsonb WHERE extraction_id=@id",connection)) { update.Parameters.AddWithValue("id",Guid.Parse(saved.ExtractionId));await update.ExecuteNonQueryAsync(); }
        var data=await repository.GetPersistedExportAsync(saved.ExtractionId);Assert.Equal(0.0123456789m,data!.PersistedData.GetProperty("snapshot").GetProperty("futureClinicalField").GetProperty("precision").GetDecimal());
        foreach(var format in new[]{"json","fhir","csv"}) { using var response=await c.GetAsync(Url(Source(),saved.ExtractionId,format));Assert.True(response.IsSuccessStatusCode,await response.Content.ReadAsStringAsync()); }
        await using(var command=new NpgsqlCommand("SELECT (SELECT count(*) FROM extraction_runs),(SELECT count(*) FROM clinical_export_audit)",connection)) { await using var reader=await command.ExecuteReaderAsync();Assert.True(await reader.ReadAsync());Assert.Equal(1,reader.GetInt64(0));Assert.Equal(3,reader.GetInt64(1)); }
        await using(var legacy=new NpgsqlCommand("UPDATE extraction_runs SET export_snapshot_json=NULL,recommendations_json=NULL,recommendation_coverage_json=NULL WHERE extraction_id=@id",connection)) { legacy.Parameters.AddWithValue("id",Guid.Parse(saved.ExtractionId));await legacy.ExecuteNonQueryAsync(); }
        data=await repository.GetPersistedExportAsync(saved.ExtractionId);Assert.Null(data!.Extraction.OtherRecommendations);Assert.NotEmpty(data.Limitations);Assert.True(data.PersistedData.TryGetProperty("storage",out _));
        Assert.Equal(0,f.Azure.Calls);Assert.Equal(0,f.Local?.Calls ?? 0);
    }
    [Fact]
    public void MissingWholeEvidence_IsNullAndRequiresReviewWithoutManufacturedQuotes()
    {
        var saved=Saved();var document=Projection(saved with { Medications=[saved.Medications[0] with { Evidence=null! }] });
        Assert.Null(document.Medications[0].Evidence.Quote);Assert.Equal("requires_review",document.Medications[0].VerificationStatus);
        foreach(var format in new[]{"json","fhir","csv"}) Assert.NotEmpty(ClinicalExportFormats.Render(document,format).Bytes);
    }
    [Fact]
    public void AllTwentyFiveRecommendationFixtures_ExportAllFiveCategoriesNarrativeAmbiguityAndMultipleMiscellaneousInstructions()
    {
        foreach(var test in Stage18RecommendationTests.Cases())
        {
            var source=Source(test.Source);var mapped=new ClinicalResultValidator().MapResilient(test.Candidate,test.Source,"offline-stage19-"+test.Name);
            var saved=mapped with { ExtractionId=ClinicalWorkspaceEndpoints.ExecutionId(source).ToString("D"),Saved=true,NoteText=test.Source,
                ModelMetadata=mapped.ModelMetadata with { SourceIdentity=new(source.Uhid,source.OpNumber,source.OpNoteId,source.SourceHash,source.SourceVersion) } };
            var projection=Projection(saved,test.Source);
            Assert.Equal(test.FollowUps.Length,projection.FollowUps!.Count);Assert.Equal(test.CareAdvice.Length,projection.CareAdvice!.Count);Assert.Equal(test.Other.Length,projection.OtherRecommendations!.Count);
            foreach(var format in new[]{"json","fhir","csv"}) Assert.NotEmpty(ClinicalExportFormats.Render(projection,format).Bytes);
        }
    }
    [Fact]
    public void ConsistencyChecks_RejectLossTamperedEvidenceAssertionsAndDuplicateIds()
    {
        var document=Projection();var med=document.Medications[0];
        foreach(var bad in new[] { document with { Medications=[] },document with { Medications=[med with { AssertionStatus="new_order" }] },
            document with { Medications=[med with { Evidence=med.Evidence with { Quote="invented" } }] },
            document with { Source=document.Source with { OpNumber="different" } } }) Assert.Throws<InvalidOperationException>(()=>ClinicalExportFormats.Render(bad,"json"));
        byte[] bytes=ClinicalExportFormats.Fhir(document);var fhir=JsonNode.Parse(bytes)!;
        fhir["entry"]![1]!["resource"]!["subject"]!["reference"]="urn:uuid:missing";
        Assert.Throws<InvalidOperationException>(()=>ClinicalExportFormats.ValidateFhir(JsonSerializer.SerializeToUtf8Bytes(fhir),document));
        fhir=JsonNode.Parse(bytes)!; fhir["entry"]![1]!["resource"]!.AsObject().Remove("status");
        Assert.ThrowsAny<Exception>(()=>ClinicalExportFormats.ValidateFhir(JsonSerializer.SerializeToUtf8Bytes(fhir),document));
    }
    [Fact]
    public async Task LegacyWorkflowIdentity_ExportsOnlyWithExactPersistedBinding_AnotherAuthorizedNoteCannotBorrowIt()
    {
        using var f=new WorkspaceFactory { AllowPartialExport=true };f.Source.Text=Note;using var c=f.AuthorizedClient();var source=await WorkspaceFactory.Load(c);
        var saved=Saved(source) with { ExtractionId=Guid.NewGuid().ToString("D"),FollowUps=null,CareAdvice=null,OtherRecommendations=null,RecommendationCoverage=null };
        await f.Repository.SaveExtractionAsync(saved.ExtractionId,saved);
        using var response=await c.GetAsync(Url(source,saved.ExtractionId,"json"));Assert.True(response.IsSuccessStatusCode);
        var json=await response.Content.ReadFromJsonAsync<JsonElement>();Assert.Equal(JsonValueKind.Null,json.GetProperty("otherRecommendations").ValueKind);
        var other=await WorkspaceFactory.Load(c,"note-B");using var denied=await c.GetAsync(Url(other,saved.ExtractionId,"json"));Assert.Equal(HttpStatusCode.NotFound,denied.StatusCode);Assert.Equal(0,f.Azure.Calls);
    }
    private sealed class FailingAudit : IClinicalExportAudit { public Task Record(ExportAuditRecord record,CancellationToken ct)=>throw new InvalidOperationException("synthetic audit failure"); }
    [Fact]
    public async Task FailedAudit_ReturnsNoDownloadAndNeverTriggersInference()
    {
        using var f=new WorkspaceFactory { AllowPartialExport=true,ExportAudit=new FailingAudit() };f.Source.Override=Source();var saved=Saved();await f.Repository.SaveExtractionAsync(saved.ExtractionId,saved);
        using var c=f.AuthorizedClient();using var response=await c.GetAsync(Url(Source(),saved.ExtractionId,"json"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable,response.StatusCode);Assert.Null(response.Content.Headers.ContentDisposition);Assert.DoesNotContain("synthetic audit failure",await response.Content.ReadAsStringAsync());Assert.Equal(0,f.Azure.Calls);
    }
    [Fact]
    public async Task LargeNotes_ExportWithinBounds_AndConfiguredLimitsRejectSafely()
    {
        var source=Source(Note+"\n"+new string('x',50_000));var saved=Saved(source);
        using var f=new WorkspaceFactory { AllowPartialExport=true };f.Source.Override=source;await f.Repository.SaveExtractionAsync(saved.ExtractionId,saved);using var c=f.AuthorizedClient();
        using var response=await c.GetAsync(Url(source,saved.ExtractionId,"csv"));Assert.True(response.IsSuccessStatusCode);
        f.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["ClinicalWorkspace:Export:MaxSourceCharacters"]="100";
        using var denied=await c.GetAsync(Url(source,saved.ExtractionId,"json"));Assert.Equal(HttpStatusCode.RequestEntityTooLarge,denied.StatusCode);Assert.Equal(0,f.Azure.Calls);
    }
    [PostgresFact]
    public async Task Migration_RuntimeAuditPermission_IsAppendOnly()
    {
        await using var db=new IsolatedDatabase();await db.Initialize();
        await using var connection=new NpgsqlConnection(db.ConnectionString);await connection.OpenAsync();
        await using(var schema=new NpgsqlCommand(SqlExtractionRepository.SchemaDdl,connection)) await schema.ExecuteNonQueryAsync();
        await using var stream=typeof(ClinicalExportEndpoint).Assembly.GetManifestResourceStream("Apollo.Backend.db.platform.migrations.V0012__structured_exports.sql")!;
        using var reader=new StreamReader(stream);await using(var migration=new NpgsqlCommand(await reader.ReadToEndAsync(),connection)) await migration.ExecuteNonQueryAsync();
        await using var command=new NpgsqlCommand("SELECT has_table_privilege('cx_runtime','clinical_export_audit','INSERT'),has_table_privilege('cx_runtime','clinical_export_audit','UPDATE'),has_table_privilege('cx_runtime','clinical_export_audit','DELETE'),has_table_privilege('cx_runtime','clinical_export_audit','TRUNCATE')",connection);
        await using var permissions=await command.ExecuteReaderAsync();Assert.True(await permissions.ReadAsync());Assert.True(permissions.GetBoolean(0));Assert.False(permissions.GetBoolean(1));Assert.False(permissions.GetBoolean(2));Assert.False(permissions.GetBoolean(3));
    }
    public static List<string[]> ParseCsv(byte[] bytes)
    {
        string text=Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');var rows=new List<string[]>();var row=new List<string>();var cell=new StringBuilder();bool quoted=false;
        for(int i=0;i<text.Length;i++) {char ch=text[i];if(ch=='"') {if(quoted && i+1<text.Length && text[i+1]=='"') {cell.Append('"');i++;}else quoted=!quoted;}
            else if(ch==','&&!quoted) {row.Add(cell.ToString());cell.Clear();}else if(ch=='\r'&&!quoted&&i+1<text.Length&&text[i+1]=='\n') {row.Add(cell.ToString());cell.Clear();rows.Add(row.ToArray());row.Clear();i++;}else cell.Append(ch);}
        Assert.False(quoted);Assert.Empty(cell.ToString());return rows;
    }
}
