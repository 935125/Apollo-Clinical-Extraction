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
    public async Task ProductionAngular_RealApi_ReadOnlyPostgres_OfflineFoundry_Playwright()
    {
        await using var db = new IsolatedDatabase(); await db.Initialize(); await ClinicalWorkspacePostgresTests.Seed(db);
        using var factory = new WorkspaceFactory { DatabaseConnection = db.ConnectionString, HospitalSchema = db.Schema };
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
        proxy.MapGet("/__test/counters", () => Results.Json(new { foundryCalls = factory.Azure.Calls, localCalls = factory.Local?.Calls ?? 0 }));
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
            var start = new ProcessStartInfo("node", "e2e/final-workspace-e2e.mjs") { WorkingDirectory = Path.Combine(root, "frontend"), UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            start.Environment["APOLLO_WORKSPACE_E2E_URL"] = proxy.Urls.Single();
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch { process.Kill(true); throw; }
            string output = await stdout + await stderr;
            string evidence = Path.Combine(root, "docs", "final-ui-evidence"); Directory.CreateDirectory(evidence);
            await File.WriteAllTextAsync(Path.Combine(evidence, "playwright-command.log"), output);
            Assert.True(process.ExitCode == 0, output);
            Assert.Equal(1, factory.Azure.Calls); Assert.Equal(0, factory.Local.Calls);
            Assert.Equal(1, await db.Count("extraction_runs"));
        }
        finally { await proxy.StopAsync(); files.Dispose(); }
    }
}
