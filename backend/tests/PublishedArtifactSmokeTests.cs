using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace Apollo.Backend.Tests;

public sealed class PublishedArtifactFactAttribute : FactAttribute
{
    public PublishedArtifactFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("APOLLO_PUBLISH_ROOT")))
            Skip = "Set APOLLO_PUBLISH_ROOT to a fresh isolated production publish artifact.";
    }
}

public sealed class PublishedArtifactSmokeTests
{
    [PublishedArtifactFact]
    public async Task ProductionArtifact_ServesSpaAndAssets_AndRejectsUnauthenticatedClinicalAccess()
    {
        string root = Path.GetFullPath(Environment.GetEnvironmentVariable("APOLLO_PUBLISH_ROOT")!);
        Assert.True(File.Exists(Path.Combine(root, "Apollo.Backend.dll")));
        Assert.Empty(Directory.EnumerateFiles(root, "appsettings.Development.json", SearchOption.AllDirectories));
        foreach (string name in new[] { "tests", "bin", "obj", "dist", "tools", "logs" })
            Assert.False(Directory.Exists(Path.Combine(root, name)));
        string temporary = Path.Combine(Path.GetTempPath(), "apollo-artifact-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder(); names.AddIpAddress(IPAddress.Loopback); names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        string password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string certificatePath = Path.Combine(temporary, "localhost.pfx");
        await File.WriteAllBytesAsync(certificatePath, certificate.Export(X509ContentType.Pfx, password));
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(root, "Apollo.Backend.dll"));
        var inherited = start.Environment.ToDictionary(p => p.Key, p => p.Value);
        start.Environment.Clear(); // Never inherit workstation secrets, hospital configuration or Development defaults.
        foreach (string name in new[] { "PATH", "SystemRoot", "WINDIR", "TEMP", "TMP", "TMPDIR", "DOTNET_ROOT", "HOME", "USERPROFILE" })
            if (inherited.TryGetValue(name, out var value)) start.Environment[name] = value;
        foreach (var pair in new Dictionary<string, string>
        {
            ["DOTNET_ENVIRONMENT"] = "Production", ["ASPNETCORE_ENVIRONMENT"] = "Production",
            ["ASPNETCORE_URLS"] = $"https://127.0.0.1:{port}",
            ["Kestrel__Certificates__Default__Path"] = certificatePath, ["Kestrel__Certificates__Default__Password"] = password,
            ["Security__LocalDemoMode"] = "false", ["Security__Authority"] = "https://synthetic.invalid", ["Security__Audience"] = "synthetic-artifact",
            ["Security__LedgerEncryptionKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            ["Foundry__Endpoint"] = "https://synthetic.openai.azure.com", ["Foundry__DeploymentName"] = "synthetic-artifact",
            ["Foundry__TargetModel"] = "gpt-6.1-sol", ["Foundry__AuthenticationMode"] = "ApiKey", ["Foundry__ApiKey"] = "synthetic-not-a-service-credential",
            ["Emr__Messaging__WorkerEnabled"] = "false", ["ClinicalWorkspace__WriteBack__Enabled"] = "false"
        }) start.Environment[pair.Key] = pair.Value;
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEndAsync();
        try
        {
            using var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, cert, _, _) => cert?.GetCertHashString() == certificate.GetCertHashString() };
            using var client = new HttpClient(handler) { BaseAddress = new($"https://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(3) };
            bool alive = false;
            for (int attempt = 0; attempt < 100 && !process.HasExited; attempt++)
            {
                try { alive = (await client.GetAsync("/health/live")).IsSuccessStatusCode; if (alive) break; }
                catch (HttpRequestException) { }
                catch (TaskCanceledException) { }
                await Task.Delay(100);
            }
            Assert.True(alive, "Published Production host failed its isolated HTTPS liveness smoke check.");
            string index = await client.GetStringAsync("/"); Assert.Contains("<app-root", index);
            string script = Regex.Match(index, "src=\"([^\"]+\\.js)\"").Groups[1].Value; Assert.NotEmpty(script);
            Assert.True((await client.GetAsync(script)).IsSuccessStatusCode);
            Assert.Contains("<app-root", await client.GetStringAsync("/clinical-workspace/reload"));
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/emr/auth/me")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/unknown-artifact-route")).StatusCode);
            using var live = await client.GetAsync("/health/live");
            Assert.Equal("nosniff", live.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("no-referrer", live.Headers.GetValues("Referrer-Policy").Single());
            Assert.True(live.Headers.CacheControl?.NoStore);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/v1/emr/auth/dev-session", null)).StatusCode);
            // Missing prerequisite configuration fails readiness before any database connection or inference.
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(); await output; await errors;
            File.Delete(certificatePath); Directory.Delete(temporary);
        }
    }
}
