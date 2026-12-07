using System.Diagnostics;
using System.Security.Cryptography;

namespace Apollo.Backend.Tests;

public sealed class Phase2ProductionStartupTests
{
    [PublishedArtifactFact]
    public async Task ActualProductionArtifact_RejectsMissingTrustAudienceAndPersistentLedgerKey()
    {
        string root = Path.GetFullPath(Environment.GetEnvironmentVariable("APOLLO_PUBLISH_ROOT")!);
        foreach (string missing in new[] { "Security__Authority", "Security__Audience", "Security__LedgerEncryptionKey" })
        {
            var start = new ProcessStartInfo("dotnet") { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(Path.Combine(root, "Apollo.Backend.dll"));
            var essential = start.Environment.ToDictionary(p => p.Key, p => p.Value); start.Environment.Clear();
            foreach (string name in new[] { "PATH", "SystemRoot", "WINDIR", "TEMP", "TMP", "TMPDIR", "DOTNET_ROOT", "HOME", "USERPROFILE" })
                if (essential.TryGetValue(name, out var value)) start.Environment[name] = value;
            foreach (var pair in new Dictionary<string, string>
            {
                ["DOTNET_ENVIRONMENT"] = "Production", ["ASPNETCORE_ENVIRONMENT"] = "Production", ["ASPNETCORE_URLS"] = "http://127.0.0.1:0",
                ["Security__Authority"] = "https://synthetic.invalid", ["Security__Audience"] = "synthetic-artifact",
                ["Security__LedgerEncryptionKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                ["Foundry__Endpoint"] = "https://synthetic.openai.azure.com", ["Foundry__DeploymentName"] = "synthetic",
                ["Foundry__TargetModel"] = "gpt-6.1-sol", ["Foundry__AuthenticationMode"] = "ApiKey", ["Foundry__ApiKey"] = "synthetic-not-a-live-credential",
                ["Emr__Messaging__WorkerEnabled"] = "false", ["ClinicalWorkspace__WriteBack__Enabled"] = "false"
            }) start.Environment[pair.Key] = pair.Value;
            start.Environment[missing] = "";
            using var process = Process.Start(start)!; var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
                Assert.NotEqual(0, process.ExitCode);
                string diagnostic = await output + await errors;
                Assert.Contains(missing == "Security__LedgerEncryptionKey" ? "persistent ledger key ring" : "Secure mode requires an HTTPS", diagnostic);
            }
            finally { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); await output; await errors; }
        }
    }
}
