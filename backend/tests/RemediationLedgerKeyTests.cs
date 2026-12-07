using Apollo.Backend.Clinical;
using Apollo.Backend.Security;
using Apollo.Backend.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Diagnostics;

namespace Apollo.Backend.Tests;

public sealed class RemediationLedgerKeyTests
{
    private const string Key = "synthetic-persistent-key-1234567890-ABCDE";
    private static FoundryExtraction Payload() => new(new([], [], [], [], []), new("foundry", "model", "deployment", "accepted", null, 1, true));

    [Fact]
    public async Task PersistentPayloadReopensAcrossFreshTestHost()
    {
        string? inheritedFixture = Environment.GetEnvironmentVariable("APOLLO_LEDGER_RESTART_FIXTURE");
        if (inheritedFixture is not null)
        {
            // This branch runs in a fresh test-host process, using only synthetic ciphertext and key material.
            Assert.NotNull(StagedPayloadProtector.Open(await File.ReadAllBytesAsync(inheritedFixture), "synthetic-restart", Key));
            return;
        }
        string fixture = Path.Combine(Path.GetTempPath(), "apollo-ledger-restart-" + Guid.NewGuid().ToString("N") + ".bin");
        await File.WriteAllBytesAsync(fixture, StagedPayloadProtector.Seal(Payload(), "synthetic-restart", Key));
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("vstest"); start.ArgumentList.Add(typeof(RemediationLedgerKeyTests).Assembly.Location);
        start.ArgumentList.Add("/TestCaseFilter:FullyQualifiedName=Apollo.Backend.Tests.RemediationLedgerKeyTests.PersistentPayloadReopensAcrossFreshTestHost");
        start.Environment["APOLLO_LEDGER_RESTART_FIXTURE"] = fixture;
        using var child = Process.Start(start)!;
        var output = child.StandardOutput.ReadToEndAsync(); var errors = child.StandardError.ReadToEndAsync();
        try
        {
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45));
            Assert.True(child.ExitCode == 0, "Fresh test host could not decrypt the persisted synthetic ledger payload.");
        }
        finally
        {
            if (!child.HasExited) child.Kill(true);
            await child.WaitForExitAsync(); await output; await errors; File.Delete(fixture);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" , ; ")]
    [InlineData("short")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("synthetic-invalid-key\n-with-control-123456789")]
    public async Task InvalidProductionKeysFailStartupWithoutExposingTheirValue(string? key)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Security:LedgerEncryptionKey"] = key }).Build();
        var host = new HostApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Production" });
        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => new LedgerKeyStartupValidation(config, host.Environment).StartAsync(default));
        if (!string.IsNullOrWhiteSpace(key)) Assert.DoesNotContain(key, error.Message);
    }

    [Fact]
    public async Task ValidPersistentKeyAndHistoricalRotationPreserveTheExistingPayloadFormat()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Security:LedgerEncryptionKey"] = Key }).Build();
        var host = new HostApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Production" });
        await new LedgerKeyStartupValidation(config, host.Environment).StartAsync(default);
        var beforeRestart = StagedPayloadProtector.Seal(Payload(), "execution-a", Key);
        Assert.Equal(1, beforeRestart[0]);
        Assert.NotNull(StagedPayloadProtector.Open(beforeRestart, "execution-a", Key));
        Assert.Null(StagedPayloadProtector.Open(beforeRestart, "execution-b", Key));
        Assert.Null(StagedPayloadProtector.Open(beforeRestart, "execution-a", "wrong-key"));
        beforeRestart[^1] ^= 1;
        Assert.Null(StagedPayloadProtector.Open(beforeRestart, "execution-a", Key));
        Assert.Null(StagedPayloadProtector.Open([1, 2, 3], "execution-a", Key));
        var historical = StagedPayloadProtector.Seal(Payload(), "historical", "old-short-passphrase");
        LedgerKeyConfiguration.Validate(Key + ";old-short-passphrase", true);
        Assert.NotNull(StagedPayloadProtector.Open(historical, "historical", Key + ";old-short-passphrase"));
        Assert.Throws<OptionsValidationException>(() => StagedPayloadProtector.Seal(Payload(), "execution-a", " ; "));
    }
}
