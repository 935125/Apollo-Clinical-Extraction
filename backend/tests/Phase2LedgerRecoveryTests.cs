using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Apollo.Backend.Tests;

public sealed class Phase2LedgerRecoveryTests
{
    private sealed record Recovery(string Connection, string KeyRing, InferenceExecutionIdentity Identity);

    private static async Task Run(string executable, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(); var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
            Assert.True(process.ExitCode == 0, "Disposable backup/restore process failed: " + Path.GetFileName(executable));
        }
        finally { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); await output; await errors; }
    }

    [PostgresFact]
    public async Task BackupRestoreAndFreshApplicationProcess_RecoverEncryptedStagedResponseWithoutInference()
    {
        string? childFixture = Environment.GetEnvironmentVariable("APOLLO_PHASE2_LEDGER_CHILD");
        if (childFixture is not null)
        {
            var fixture = JsonSerializer.Deserialize<Recovery>(await File.ReadAllTextAsync(childFixture))!;
            IsolatedDatabase.ValidateTarget(fixture.Connection, approved: true);
            var ledger = new SqlInferenceExecutionLedger(fixture.Connection, fixture.KeyRing);
            var recovered = await ledger.ReserveOrInspectAsync(fixture.Identity, 1, TimeSpan.FromSeconds(30), default);
            Assert.Equal(LedgerReservationDecision.ResumeFromStagedResponse, recovered.Decision);
            Assert.NotNull(recovered.StagedResponse); Assert.Equal(1, recovered.ProviderCallsRequested); Assert.Equal(1, recovered.ProviderCallsCompleted);
            var replica = new SqlInferenceExecutionLedger(fixture.Connection, fixture.KeyRing);
            Assert.Equal(LedgerReservationDecision.BlockedConcurrentInFlight,
                (await replica.ReserveOrInspectAsync(fixture.Identity, 1, TimeSpan.FromSeconds(30), default)).Decision);
            return;
        }
        await using var database = new IsolatedDatabase(); await database.Initialize();
        await new SqlExtractionRepository(database.ConnectionString, NullLogger<SqlExtractionRepository>.Instance, autoInitializeSchema: true).EnsureSchemaAsync();
        string oldKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string keyRing = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) + ";" + oldKey;
        var identity = InferenceExecutionIdentity.Create(Guid.NewGuid(), null, null, null, Guid.NewGuid().ToString(),
            "Synthetic ledger recovery fixture.", "MicrosoftFoundry", "synthetic", "synthetic", "synthetic");
        var ledgerBefore = new SqlInferenceExecutionLedger(database.ConnectionString, oldKey);
        var reserved = await ledgerBefore.ReserveOrInspectAsync(identity, 1, TimeSpan.FromSeconds(30), default);
        await ledgerBefore.MarkInferenceInFlightAsync(identity.ExecutionKey, default, reserved.LeaseToken);
        var payload = new FoundryExtraction(new([], [], [], [], []), new("foundry", "synthetic", "synthetic", "accepted", null, 1, true));
        await ledgerBefore.RecordResponseReceivedAsync(identity.ExecutionKey, "MicrosoftFoundry", payload, default, reserved.LeaseToken);
        await ledgerBefore.RecordPersistenceFailureAsync(identity.ExecutionKey, "SYNTHETIC_RECOVERY_TEST", default, reserved.LeaseToken);
        var settings = new NpgsqlConnectionStringBuilder(database.ConnectionString);
        string restoredDatabase = "cx_audit_test_restore_" + Guid.NewGuid().ToString("N");
        string evidence = Environment.GetEnvironmentVariable("APOLLO_EVALUATION_OUTPUT_ROOT") ?? Path.GetTempPath();
        string owned = Path.Combine(evidence, "ledger-backup-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(owned);
        string dump = Path.Combine(owned, "synthetic.dump"), fixtureFile = Path.Combine(owned, "synthetic-recovery.json");
        await using var admin = new NpgsqlConnection(database.ConnectionString); await admin.OpenAsync();
        async Task<byte[]> Cipher(NpgsqlConnection connection)
        {
            await using var query = new NpgsqlCommand($"SELECT encrypted_candidate_payload FROM \"{database.Schema}\".inference_execution_ledger WHERE execution_key=@key", connection);
            query.Parameters.AddWithValue("key", identity.ExecutionKey); return (byte[])(await query.ExecuteScalarAsync())!;
        }
        byte[] original = await Cipher(admin); Assert.Equal(1, original[0]);
        await using (var create = new NpgsqlCommand($"CREATE DATABASE \"{restoredDatabase}\"", admin)) await create.ExecuteNonQueryAsync();
        try
        {
            var restoredSettings = new NpgsqlConnectionStringBuilder(settings.ConnectionString) { Database = restoredDatabase, Pooling = false };
            IsolatedDatabase.ValidateTarget(restoredSettings.ConnectionString, approved: true);
            await using (var restore = new NpgsqlConnection(restoredSettings.ConnectionString))
            {
                await restore.OpenAsync();
                await using var prepare = new NpgsqlCommand($"COMMENT ON DATABASE \"{restoredDatabase}\" IS '{IsolatedDatabase.DisposableMarker}'; CREATE EXTENSION vector", restore);
                await prepare.ExecuteNonQueryAsync();
            }
            string[] common = ["-h", settings.Host!, "-p", settings.Port.ToString(), "-U", settings.Username!];
            await Run(Environment.GetEnvironmentVariable("APOLLO_PG_DUMP") ?? "pg_dump", [.. common, "-d", settings.Database!, "--schema", database.Schema, "--format=custom", "--file", dump]);
            await Run(Environment.GetEnvironmentVariable("APOLLO_PG_RESTORE") ?? "pg_restore", [.. common, "-d", restoredDatabase, "--no-owner", "--exit-on-error", dump]);
            await using (var restored = new NpgsqlConnection(restoredSettings.ConnectionString))
            {
                await restored.OpenAsync(); byte[] restoredCipher = await Cipher(restored); Assert.Equal(original, restoredCipher);
                Assert.Null(StagedPayloadProtector.Open(restoredCipher, identity.ExecutionKey, "synthetic-wrong-key"));
            }
            await File.WriteAllTextAsync(fixtureFile, JsonSerializer.Serialize(new Recovery(restoredSettings.ConnectionString, keyRing, identity)));
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("vstest"); start.ArgumentList.Add(typeof(Phase2LedgerRecoveryTests).Assembly.Location);
            start.ArgumentList.Add("/TestCaseFilter:FullyQualifiedName=Apollo.Backend.Tests.Phase2LedgerRecoveryTests.BackupRestoreAndFreshApplicationProcess_RecoverEncryptedStagedResponseWithoutInference");
            start.Environment["APOLLO_PHASE2_LEDGER_CHILD"] = fixtureFile;
            using var child = Process.Start(start)!; var stdout = child.StandardOutput.ReadToEndAsync(); var stderr = child.StandardError.ReadToEndAsync();
            try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60)); Assert.Equal(0, child.ExitCode); }
            finally { if (!child.HasExited) child.Kill(true); await child.WaitForExitAsync(); await stdout; await stderr; }
            await File.WriteAllTextAsync(Path.Combine(owned, "receipt.json"), JsonSerializer.Serialize(new
            { classification = "VERIFIED", realPostgreSqlBackupRestore = true, historicalV1CipherBytesPreserved = true, secondaryKeyRotation = true,
              freshApplicationProcessRecovery = true, wrongKeyDenied = true, additionalInferenceCalls = 0,
              cipherSha256 = Convert.ToHexString(SHA256.HashData(original)), limitation = "Synthetic keys on one host; institutional key custody and multi-host replicas remain unverified." }));
        }
        finally
        {
            File.Delete(fixtureFile); // Contains synthetic key material; never retain or log it.
            await using var drop = new NpgsqlCommand($"DROP DATABASE \"{restoredDatabase}\" WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
    }
}
