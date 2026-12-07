using System.Diagnostics;
using System.Net;
using Apollo.Backend.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Apollo.Backend.Clinical;
using Apollo.Backend.Emr;
using Apollo.Backend.Workspace;
using Npgsql;

namespace Apollo.Backend.Tests;

public sealed class WorkspaceBrowserFactAttribute : FactAttribute
{
    public WorkspaceBrowserFactAttribute() {
        if (Environment.GetEnvironmentVariable("APOLLO_WORKSPACE_BROWSER") != "1"
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION")))
            Skip = "Explicit offline Playwright run requires APOLLO_WORKSPACE_BROWSER=1 and dedicated cx_audit_test PostgreSQL.";
    }
}
public class ClinicalWorkspaceBrowserTests
{
    [WorkspaceBrowserFact]
    public Task ProductionAngular_RealApi_ReadOnlyPostgres_OfflineFoundry_Playwright() => Run(false);

    [WorkspaceBrowserFact]
    public Task SeededS1Note_SyntheticAuthorization_OfflineFoundry_Playwright() => Run(true);

    [WorkspaceBrowserFact]
    public Task SeededS1Note_CompleteIndependentCandidate_PreservesAllCategories_Playwright() => Run(true,completeS1:true);

    [WorkspaceBrowserFact]
    public Task Stage18_Thyronorm_FiveAccordions_EmptyOther_Playwright() => Run(false, true);

    [WorkspaceBrowserFact]
    public Task Stage18_AllFiveCategories_MultipleOther_Playwright() => Run(false, true, true);

    [WorkspaceBrowserFact]
    public Task Stage19_SavedExports_DesktopMobile_RealDownloads_NoInference_Playwright() => Run(false,stage19:true);

    [WorkspaceBrowserFact]
    public async Task Stage20_Procedure_Jsonb_WriteBack_Download_Playwright()
    {
        await using var clone=new Stage20Clone();await clone.Initialize();
        await using var connection = new NpgsqlConnection(clone.ApolloConnection); await connection.OpenAsync();
        await using var previous = new NpgsqlCommand($"SELECT updateddate FROM \"{clone.Schema}\".opemrnotes_nlp WHERE id='2'", connection);
        object? otherTimestamp = await previous.ExecuteScalarAsync(); DateTime before = DateTime.UtcNow.AddSeconds(-1);
        await Run(false,stage20:clone);
        Assert.NotNull(await clone.Json());Assert.Null(await clone.Json("2"));
        await using var timestamps = new NpgsqlCommand($"SELECT a.updateddate BETWEEN @before AND @after, b.updateddate=@other FROM \"{clone.Schema}\".opemrnotes_nlp a CROSS JOIN \"{clone.Schema}\".opemrnotes_nlp b WHERE a.id='1' AND b.id='2'", connection);
        timestamps.Parameters.AddWithValue("before", before); timestamps.Parameters.AddWithValue("after", DateTime.UtcNow.AddSeconds(1));
        timestamps.Parameters.AddWithValue("other", otherTimestamp!);
        await using var reader = await timestamps.ExecuteReaderAsync(); Assert.True(await reader.ReadAsync());
        Assert.True(reader.GetBoolean(0)); Assert.True(reader.GetBoolean(1));
    }
    [WorkspaceBrowserFact]
    public async Task SuppliedProcedure_DifferingMessages_BlockWritebackAndKeepSelectedResult_Playwright()
    {
        await using var clone=new Stage20Clone();await clone.Initialize();
        using var factory=await SuppliedProcedureAuditTests.Configure(clone);
        await Run(false,stage20:clone,overrideFactory:factory,suppliedPolicy:true);
        Assert.Null(await clone.Json());Assert.Null(await clone.Json("2"));
    }

    [WorkspaceBrowserFact]
    public async Task EhisSource_OneOp_TwoEncounterNotes_SaveOnlySelectedRow_Playwright()
    {
        await using var clone=new Stage20Clone();await clone.Initialize();
        await Run(false,stage20:clone,exactEncounters:true);
        Assert.Equal("1",(await clone.Json("1"))!.Value.GetProperty("source").GetProperty("opNoteId").GetString());
        Assert.Equal("2",(await clone.Json("2"))!.Value.GetProperty("source").GetProperty("opNoteId").GetString());
        Assert.Null(await clone.Json("3"));
    }

    [WorkspaceBrowserFact]
    public async Task SingleAndMultipleWorkspace_CompleteJourney_Playwright()
    {
        await using var clone = new Stage20Clone();
        await clone.Initialize();
        string listSha = await IncomingRecommendationsQueueTests.InstallProposedListProcedure(clone);

        // Set controlled createddate timestamps: notes 1 & 2 within 1 hour, note 3 at 3 hours ago,
        // and an extra note 4 at 48 hours ago (with recent updateddate to confirm createddate filtering).
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await using (var conn = new NpgsqlConnection(clone.ApolloConnection))
        {
            await conn.OpenAsync();
            await using var update = new NpgsqlCommand($"""
                UPDATE "{clone.Schema}".opemrnotes_nlp SET createddate = @t1, updateddate = @t1 WHERE id = '1';
                UPDATE "{clone.Schema}".opemrnotes_nlp SET createddate = @t2, updateddate = @t2 WHERE id = '2';
                UPDATE "{clone.Schema}".opemrnotes_nlp SET createddate = @t3, updateddate = @t3 WHERE id = '3';
                INSERT INTO "{clone.Schema}".opemrnotes_nlp VALUES ('4', 'SYN-OP-OLD', 'Older note outside window.', @t4, @t2, NULL);
                INSERT INTO "{clone.Schema}".assignments VALUES (@subject, 'SYN-UHID-OLD', 'SYN-OP-OLD', '4', @t4);
                """, conn);
            update.Parameters.AddWithValue("t1", now.AddMinutes(-35));
            update.Parameters.AddWithValue("t2", now.AddMinutes(-10));
            update.Parameters.AddWithValue("t3", now.AddHours(-3));
            update.Parameters.AddWithValue("t4", now.AddHours(-48));
            update.Parameters.AddWithValue("subject", SyntheticRecommendations.Subject);
            await update.ExecuteNonQueryAsync();
        }

        using var factory = clone.Factory(enabled: false);
        factory.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedure"] = "sp_list_opemrnotes_nlp";
        factory.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApproved"] = "true";
        factory.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureApprovalReference"] = "OFFLINE-SYNTHETIC-PLAYWRIGHT-ONLY";
        factory.ExtraConfiguration["ClinicalWorkspace:Ehis:ListProcedureSha256"] = listSha;

        await Run(false, stage20: clone, overrideFactory: factory, singleMultiple: true);
        // Writeback was disabled; queue browsing and Single Note extraction must never write to opemrnotes_nlp.
        Assert.Null(await clone.Json("1"));
        Assert.Null(await clone.Json("2"));
        Assert.Null(await clone.Json("3"));
        Assert.Null(await clone.Json("4"));
    }

    private static async Task Run(bool syntheticAuthorization, bool stage18 = false, bool withOther = false, bool stage19 = false, Stage20Clone? stage20 = null, WorkspaceFactory? overrideFactory = null, bool suppliedPolicy=false,bool completeS1=false,bool exactEncounters=false,bool singleMultiple=false)
    {
        await using var db = new IsolatedDatabase(); await db.Initialize(); await ClinicalWorkspacePostgresTests.Seed(db);
        using var factory = overrideFactory ?? stage20?.Factory() ?? new WorkspaceFactory { DatabaseConnection = db.ConnectionString,
            HospitalSchema = syntheticAuthorization || stage18 || stage19 ? null : db.Schema, CloudApproved = !syntheticAuthorization,
            AllowPartialExport=stage19,ValidationMode=stage19 ? "FactLevelResilient" : "Strict" };
        if (stage19)
        {
            factory.Source.Override=Stage19ExportTests.Source();factory.Azure.CandidateOverride=Stage19ExportTests.Candidate();
        }
        if(stage20 is not null)factory.Azure.CandidateOverride=Stage19ExportTests.Candidate();
        if (syntheticAuthorization)
        {
            factory.Source.Override = WorkspaceCloudAuthorizationTests.ManifestNotes().Single(n => n.Uhid == "SYN-UHID-001" && n.OpNumber == "SYN-OP-001-03");
            factory.Azure.Mode = "workspace-s1";
            if(completeS1){factory.Azure.Mode="success";factory.Azure.CandidateOverride=FollowUpAuditTests.CompleteS1Candidate();}
        }
        if (stage18)
        {
            string text = Stage18RecommendationTests.ThyronormNote;
            var candidate = Stage18RecommendationTests.ThyronormCandidate();
            if (withOther)
            {
                text += "\nProvide a medical certificate.\nConsult neurology for initial assessment.";
                candidate = candidate with { OtherRecommendations = [
                    new("Provide a medical certificate.","supporting_documents",null,null,new("Provide a medical certificate.",1)),
                    new("Consult neurology for initial assessment.","specialist_consultation",null,null,new("Consult neurology for initial assessment.",1))] };
            }
            factory.Source.Override = new("SYN-STAGE18-001", "SYN-STAGE18-OP1", "SYN-STAGE18-NOTE1",
                new DateTimeOffset(2026,11,30,10,0,0,TimeSpan.Zero),text,EmrHash.Text(text),EmrHash.Text(text));
            factory.Azure.CandidateOverride = candidate;
        }
        using var upstream = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        upstream.DefaultRequestHeaders.Add("X-Test-Subject", SyntheticRecommendations.Subject.ToString());
        var location = new DirectoryInfo(AppContext.BaseDirectory);
        while (location != null && !(Directory.Exists(Path.Combine(location.FullName, "frontend")) && Directory.Exists(Path.Combine(location.FullName, "backend")))) location = location.Parent;
        string root = location?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
        string assets = Path.Combine(root, "frontend", "dist", "cx-review-ui", "browser");
        Assert.True(File.Exists(Path.Combine(assets, "index.html")), "Build the Angular production bundle before browser verification.");
        var builder = WebApplication.CreateSlimBuilder(); builder.Configuration.Sources.Clear(); builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        await using var proxy = builder.Build();
        var files = new PhysicalFileProvider(assets);
        proxy.UseStaticFiles(new StaticFileOptions { FileProvider = files });
        proxy.MapGet("/__test/counters", () => Results.Json(new { foundryCalls = factory.Azure.Calls, localCalls = 0 }));
        proxy.Map("/api/{**path}", async context => {
            using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), context.Request.Path + context.Request.QueryString);
            if (context.Request.ContentLength > 0) request.Content = new StreamContent(context.Request.Body);
            foreach (var header in context.Request.Headers) {
                if (header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase) || header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
                if (!request.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray())) request.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
            }
            using var response = await upstream.SendAsync(request, context.RequestAborted);
            context.Response.StatusCode = (int)response.StatusCode;
            foreach (var header in response.Headers.Concat(response.Content.Headers))
                if (!header.Key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)) context.Response.Headers[header.Key] = header.Value.ToArray();
            await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
        });
        proxy.MapFallbackToFile("index.html", new StaticFileOptions { FileProvider = files });
        await proxy.StartAsync();
        // The proxy has an ephemeral origin; exercise the real origin check with that trusted test origin.
        factory.Services.GetRequiredService<IConfiguration>()["Security:AllowedOrigins:0"] = proxy.Urls.Single();
        try {
            string evidence=Path.Combine(Environment.GetEnvironmentVariable("APOLLO_EVALUATION_OUTPUT_ROOT")??Path.GetTempPath(),"browser-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(evidence);
            var start = new ProcessStartInfo("node", singleMultiple ? "e2e/single-multiple-workspace-e2e.mjs" : exactEncounters ? "e2e/exact-encounter-writeback-e2e.mjs" : suppliedPolicy ? "e2e/supplied-procedure-policy-e2e.mjs" : stage20 is not null ? "e2e/stage20-writeback-e2e.mjs" : stage19 ? "e2e/stage19-exports-e2e.mjs" : stage18 ? "e2e/stage18-recommendations-e2e.mjs" : syntheticAuthorization ? "e2e/synthetic-foundry-authorization-e2e.mjs" : "e2e/final-workspace-e2e.mjs") { WorkingDirectory = Path.Combine(root, "frontend"), UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            start.Environment["APOLLO_WORKSPACE_E2E_URL"] = proxy.Urls.Single();
            start.Environment["APOLLO_BROWSER_EVIDENCE"] = evidence;
            start.Environment["STAGE18_WITH_OTHER"] = withOther ? "1" : "0";
            start.Environment["APOLLO_COMPLETE_S1"] = completeS1 ? "1" : "0";
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch { process.Kill(true); throw; }
            string output = await stdout + await stderr;
            await File.WriteAllTextAsync(Path.Combine(evidence, stage20 is not null ? "playwright.log" : stage19 ? "playwright.log" : stage18 ? (withOther ? "browser-all-five.log" : "browser-thyronorm.log") : syntheticAuthorization ? "synthetic-authorization-playwright.log" : "playwright-command.log"), output);
            Assert.True(process.ExitCode == 0, output);
            Assert.Equal(exactEncounters ? 2 : 1, factory.Azure.Calls); Assert.Equal(exactEncounters ? 2 : 1, await (stage20?.Db ?? db).Count("extraction_runs"));
        }
        finally { await proxy.StopAsync(); files.Dispose(); }
    }
}
