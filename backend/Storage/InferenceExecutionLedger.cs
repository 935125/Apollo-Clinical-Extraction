using System.Collections.Concurrent;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Apollo.Backend.Clinical;
using Apollo.Backend.Models;
using Npgsql;
using NpgsqlTypes;

namespace Apollo.Backend.Storage;

public static class InferenceLifecycleStates
{
    public const string Received = "RECEIVED";
    public const string PreflightValidated = "PREFLIGHT_VALIDATED";
    public const string InferenceReserved = "INFERENCE_RESERVED";
    public const string InferenceInFlight = "INFERENCE_IN_FLIGHT";
    public const string ResponseReceived = "RESPONSE_RECEIVED";
    public const string Validated = "VALIDATED";
    public const string Persisted = "PERSISTED";
    public const string Completed = "COMPLETED";
    public const string ValidationRejected = "VALIDATION_REJECTED";
    public const string SafeQuarantined = "SAFE_QUARANTINED";
    public const string RetryablePreInferenceFailure = "RETRYABLE_PRE_INFERENCE_FAILURE";
    public const string PersistenceRecoveryRequired = "PERSISTENCE_RECOVERY_REQUIRED";
    public const string InferenceOutcomeUnknown = "INFERENCE_OUTCOME_UNKNOWN";
    public const string ManualReconciliationRequired = "MANUAL_RECONCILIATION_REQUIRED";
    public const string BlockedSchemaIncompatible = "BLOCKED_SCHEMA_INCOMPATIBLE";
    public const string BlockedBudgetExceeded = "BLOCKED_BUDGET_EXCEEDED";
}

public sealed class StorageSchemaIncompatibleException(string safeDiagnostic)
    : ClinicalExtractionException(
        "STORAGE_SCHEMA_INCOMPATIBLE",
        503,
        "Persistence schema is incompatible with the active clinical extraction runtime. Apply pending platform migrations before reading or executing extractions.")
{
    public string SafeDiagnostic { get; } = safeDiagnostic;
}

public sealed class StorageUnavailableException()
    : ClinicalExtractionException(
        "STORAGE_UNAVAILABLE",
        503,
        "Clinical extraction storage is temporarily unavailable.");

public sealed record InferenceExecutionIdentity(
    string ExecutionKey,
    Guid ExtractionId,
    Guid? EventId,
    Guid? NoteId,
    int? NoteVersion,
    string CorrelationId,
    string SourceHash,
    string RequestedProvider,
    string? ModelDeployment,
    string PromptVersion,
    string ValidatorVersion)
{
    public static InferenceExecutionIdentity Create(
        Guid extractionId,
        Guid? durableEventId,
        Guid? noteId,
        int? noteVersion,
        string correlationId,
        string sourceText,
        string requestedProvider,
        string? modelDeployment,
        string promptVersion,
        string validatorVersion)
    {
        string sourceHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sourceText)));
        string rawKey = durableEventId.HasValue
            ? $"emr:{durableEventId.Value:D}:{sourceHash}:{requestedProvider.Trim().ToLowerInvariant()}:{(modelDeployment ?? "default").Trim().ToLowerInvariant()}:{promptVersion}:{validatorVersion}"
            : $"direct:{extractionId:D}:{sourceHash}:{requestedProvider.Trim().ToLowerInvariant()}";
        string keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawKey))).ToLowerInvariant();
        string prefix = durableEventId.HasValue ? $"emr-{durableEventId.Value:N}" : $"direct-{extractionId:N}";
        return new InferenceExecutionIdentity(
            $"{prefix}-{keyHash[..24]}",
            extractionId,
            durableEventId,
            noteId,
            noteVersion,
            correlationId,
            sourceHash,
            requestedProvider,
            modelDeployment,
            promptVersion,
            validatorVersion);
    }
}

public enum LedgerReservationDecision
{
    ProceedWithInference,
    ResumeFromStagedResponse,
    AlreadyCompleted,
    BlockedConcurrentInFlight,
    BlockedManualReconciliationRequired,
    BlockedBudgetExceeded,
    BlockedTerminalRejection
}

public sealed record LedgerReservationOutcome(
    LedgerReservationDecision Decision,
    string LifecycleState,
    int ProviderCallsRequested,
    int ProviderCallsCompleted,
    FoundryExtraction? StagedResponse = null,
    string? LastErrorCode = null);

public sealed record InferenceLedgerSnapshot(
    string ExecutionKey,
    Guid ExtractionId,
    Guid? EventId,
    string SourceHash,
    string LifecycleState,
    int ProviderCallsRequested,
    int ProviderCallsCompleted,
    string? LastErrorCode,
    bool HasStagedPayload);

public interface IInferenceExecutionLedger
{
    Task<LedgerReservationOutcome> ReserveOrInspectAsync(
        InferenceExecutionIdentity identity,
        int maxProviderCallsPerJob,
        TimeSpan leaseDuration,
        CancellationToken ct);

    Task MarkInferenceInFlightAsync(string executionKey, CancellationToken ct);

    Task RecordResponseReceivedAsync(
        string executionKey,
        string executedProvider,
        FoundryExtraction response,
        CancellationToken ct);

    Task RecordValidationOutcomeAsync(
        string executionKey,
        bool accepted,
        string? errorCode,
        CancellationToken ct);

    Task RecordPersistenceFailureAsync(
        string executionKey,
        string errorCode,
        CancellationToken ct);

    Task RecordPreInferenceOrTransientFailureAsync(
        string executionKey,
        string errorCode,
        bool outcomeUnknown,
        CancellationToken ct);

    Task MarkCompletedAsync(
        string executionKey,
        string executedProvider,
        CancellationToken ct);

    Task<InferenceLedgerSnapshot?> GetSnapshotAsync(string executionKey, CancellationToken ct);
}

/// <summary>
/// Encrypts staged provider responses at rest in PostgreSQL using AES-256-GCM keyed from
/// non-logged process/configuration entropy plus execution identity AAD so staged responses
/// cannot be read without the runtime key or transplanted across execution keys.
/// </summary>
internal static class StagedPayloadProtector
{
    private static readonly byte[] FallbackProcessKey = RandomNumberGenerator.GetBytes(32);

    private static IReadOnlyList<byte[]> ResolveKeyRing(string? configuredMaterial)
    {
        if (string.IsNullOrWhiteSpace(configuredMaterial))
            return [FallbackProcessKey];
        var segments = configuredMaterial
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => s.Length > 0)
            .Select(s => SHA256.HashData(Encoding.UTF8.GetBytes("Apollo.Stage16.LedgerKey:" + s)))
            .ToList();
        return segments.Count > 0 ? segments : [FallbackProcessKey];
    }

    public static byte[] Seal(FoundryExtraction extraction, string executionKey, string? keyMaterial)
    {
        byte[] primaryKey = ResolveKeyRing(keyMaterial)[0];
        byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(extraction, ClinicalCandidateJson.Options);
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] tag = new byte[16];
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] aad = Encoding.UTF8.GetBytes(executionKey);

        using var aes = new AesGcm(primaryKey, 16);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);

        byte[] envelope = new byte[1 + nonce.Length + tag.Length + ciphertext.Length];
        envelope[0] = 1; // format version
        Buffer.BlockCopy(nonce, 0, envelope, 1, nonce.Length);
        Buffer.BlockCopy(tag, 0, envelope, 1 + nonce.Length, tag.Length);
        Buffer.BlockCopy(ciphertext, 0, envelope, 1 + nonce.Length + tag.Length, ciphertext.Length);
        return envelope;
    }

    public static FoundryExtraction? Open(byte[]? envelope, string executionKey, string? keyMaterial)
    {
        if (envelope == null || envelope.Length < 1 + 12 + 16 || envelope[0] != 1)
            return null;

        byte[] nonce = envelope.AsSpan(1, 12).ToArray();
        byte[] tag = envelope.AsSpan(13, 16).ToArray();
        byte[] ciphertext = envelope.AsSpan(29).ToArray();
        byte[] aad = Encoding.UTF8.GetBytes(executionKey);

        foreach (byte[] candidateKey in ResolveKeyRing(keyMaterial))
        {
            byte[] plaintext = new byte[ciphertext.Length];
            try
            {
                using var aes = new AesGcm(candidateKey, 16);
                aes.Decrypt(nonce, ciphertext, tag, plaintext, aad);
                return JsonSerializer.Deserialize<FoundryExtraction>(plaintext, ClinicalCandidateJson.Options);
            }
            catch (CryptographicException)
            {
                // Try next rotated key in ring
            }
        }
        return null;
    }
}

public sealed class InMemoryInferenceExecutionLedger(TimeProvider? clock = null, string? keyMaterial = "in-memory-stage16") : IInferenceExecutionLedger
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly object _gate = new();
    private readonly Dictionary<string, MutableEntry> _entries = new(StringComparer.Ordinal);

    private sealed class MutableEntry
    {
        public required InferenceExecutionIdentity Identity { get; init; }
        public string State { get; set; } = InferenceLifecycleStates.Received;
        public string? ExecutedProvider { get; set; }
        public int CallsRequested { get; set; }
        public int CallsCompleted { get; set; }
        public int? PromptTokens { get; set; }
        public int? CompletionTokens { get; set; }
        public int? TotalTokens { get; set; }
        public string? LastError { get; set; }
        public byte[]? EncryptedPayload { get; set; }
        public DateTimeOffset? LeaseUntil { get; set; }
    }

    public Task<LedgerReservationOutcome> ReserveOrInspectAsync(
        InferenceExecutionIdentity identity,
        int maxProviderCallsPerJob,
        TimeSpan leaseDuration,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            if (!_entries.TryGetValue(identity.ExecutionKey, out var entry))
            {
                entry = new MutableEntry
                {
                    Identity = identity,
                    State = InferenceLifecycleStates.InferenceReserved,
                    LeaseUntil = now.Add(leaseDuration)
                };
                _entries[identity.ExecutionKey] = entry;
                return Task.FromResult(new LedgerReservationOutcome(
                    LedgerReservationDecision.ProceedWithInference,
                    entry.State,
                    0,
                    0));
            }

            if (entry.State is InferenceLifecycleStates.Completed or InferenceLifecycleStates.Persisted)
            {
                return Task.FromResult(new LedgerReservationOutcome(
                    LedgerReservationDecision.AlreadyCompleted,
                    entry.State,
                    entry.CallsRequested,
                    entry.CallsCompleted));
            }

            if (entry.State == InferenceLifecycleStates.ValidationRejected)
            {
                return Task.FromResult(new LedgerReservationOutcome(
                    LedgerReservationDecision.BlockedTerminalRejection,
                    entry.State,
                    entry.CallsRequested,
                    entry.CallsCompleted,
                    null,
                    entry.LastError));
            }

            if (entry.State is InferenceLifecycleStates.ResponseReceived
                or InferenceLifecycleStates.Validated
                or InferenceLifecycleStates.PersistenceRecoveryRequired)
            {
                var staged = StagedPayloadProtector.Open(entry.EncryptedPayload, identity.ExecutionKey, keyMaterial);
                if (staged != null)
                {
                    entry.LeaseUntil = now.Add(leaseDuration);
                    return Task.FromResult(new LedgerReservationOutcome(
                        LedgerReservationDecision.ResumeFromStagedResponse,
                        entry.State,
                        entry.CallsRequested,
                        entry.CallsCompleted,
                        staged,
                        entry.LastError));
                }

                entry.State = InferenceLifecycleStates.ManualReconciliationRequired;
                entry.LastError = "STAGED_RESPONSE_UNAVAILABLE";
                return Task.FromResult(new LedgerReservationOutcome(
                    LedgerReservationDecision.BlockedManualReconciliationRequired,
                    entry.State,
                    entry.CallsRequested,
                    entry.CallsCompleted,
                    null,
                    entry.LastError));
            }

            if (entry.State == InferenceLifecycleStates.InferenceReserved)
            {
                if (entry.LeaseUntil.HasValue && entry.LeaseUntil.Value > now)
                {
                    return Task.FromResult(new LedgerReservationOutcome(
                        LedgerReservationDecision.BlockedConcurrentInFlight,
                        entry.State,
                        entry.CallsRequested,
                        entry.CallsCompleted));
                }
                // Lease expired before MarkInferenceInFlightAsync (callsRequested == 0 -> crash before inference): safe to reclaim.
            }

            if (entry.State == InferenceLifecycleStates.InferenceInFlight)
            {
                if (entry.LeaseUntil.HasValue && entry.LeaseUntil.Value > now)
                {
                    return Task.FromResult(new LedgerReservationOutcome(
                        LedgerReservationDecision.BlockedConcurrentInFlight,
                        entry.State,
                        entry.CallsRequested,
                        entry.CallsCompleted));
                }

                // Lease expired while provider call was in flight -> unknown upstream outcome; never auto re-bill.
                entry.State = InferenceLifecycleStates.ManualReconciliationRequired;
                entry.LastError = "INFERENCE_OUTCOME_UNKNOWN";
                return Task.FromResult(new LedgerReservationOutcome(
                    LedgerReservationDecision.BlockedManualReconciliationRequired,
                    entry.State,
                    entry.CallsRequested,
                    entry.CallsCompleted,
                    null,
                    entry.LastError));
            }

            if (entry.State is InferenceLifecycleStates.InferenceOutcomeUnknown or InferenceLifecycleStates.ManualReconciliationRequired)
            {
                entry.State = InferenceLifecycleStates.ManualReconciliationRequired;
                return Task.FromResult(new LedgerReservationOutcome(
                    LedgerReservationDecision.BlockedManualReconciliationRequired,
                    entry.State,
                    entry.CallsRequested,
                    entry.CallsCompleted,
                    null,
                    entry.LastError ?? "MANUAL_RECONCILIATION_REQUIRED"));
            }

            if (entry.CallsRequested >= Math.Max(1, maxProviderCallsPerJob))
            {
                entry.State = InferenceLifecycleStates.BlockedBudgetExceeded;
                entry.LastError = "INFERENCE_BUDGET_EXCEEDED";
                return Task.FromResult(new LedgerReservationOutcome(
                    LedgerReservationDecision.BlockedBudgetExceeded,
                    entry.State,
                    entry.CallsRequested,
                    entry.CallsCompleted,
                    null,
                    entry.LastError));
            }

            entry.State = InferenceLifecycleStates.InferenceReserved;
            entry.LeaseUntil = now.Add(leaseDuration);
            return Task.FromResult(new LedgerReservationOutcome(
                LedgerReservationDecision.ProceedWithInference,
                entry.State,
                entry.CallsRequested,
                entry.CallsCompleted));
        }
    }

    public Task MarkInferenceInFlightAsync(string executionKey, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(executionKey, out var entry))
            {
                entry.State = InferenceLifecycleStates.InferenceInFlight;
                entry.CallsRequested++;
            }
        }
        return Task.CompletedTask;
    }

    public Task RecordResponseReceivedAsync(string executionKey, string executedProvider, FoundryExtraction response, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(executionKey, out var entry))
            {
                entry.State = InferenceLifecycleStates.ResponseReceived;
                entry.ExecutedProvider = executedProvider;
                entry.CallsCompleted++;
                entry.PromptTokens = response.Attempt.PromptTokens;
                entry.CompletionTokens = response.Attempt.CompletionTokens;
                entry.TotalTokens = response.Attempt.TotalTokens;
                entry.EncryptedPayload = StagedPayloadProtector.Seal(response, executionKey, keyMaterial);
                entry.LastError = null;
            }
        }
        return Task.CompletedTask;
    }

    public Task RecordValidationOutcomeAsync(string executionKey, bool accepted, string? errorCode, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(executionKey, out var entry))
            {
                entry.State = accepted ? InferenceLifecycleStates.Validated : InferenceLifecycleStates.ValidationRejected;
                entry.LastError = errorCode;
                if (!accepted) entry.EncryptedPayload = null;
            }
        }
        return Task.CompletedTask;
    }

    public Task RecordPersistenceFailureAsync(string executionKey, string errorCode, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(executionKey, out var entry))
            {
                entry.State = InferenceLifecycleStates.PersistenceRecoveryRequired;
                entry.LastError = errorCode;
                entry.LeaseUntil = null;
            }
        }
        return Task.CompletedTask;
    }

    public Task RecordPreInferenceOrTransientFailureAsync(string executionKey, string errorCode, bool outcomeUnknown, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(executionKey, out var entry))
            {
                entry.State = outcomeUnknown
                    ? InferenceLifecycleStates.InferenceOutcomeUnknown
                    : InferenceLifecycleStates.RetryablePreInferenceFailure;
                entry.LastError = errorCode;
                entry.LeaseUntil = null;
            }
        }
        return Task.CompletedTask;
    }

    public Task MarkCompletedAsync(string executionKey, string executedProvider, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(executionKey, out var entry))
            {
                entry.State = InferenceLifecycleStates.Completed;
                entry.ExecutedProvider = executedProvider;
                entry.EncryptedPayload = null;
                entry.LastError = null;
                entry.LeaseUntil = null;
            }
        }
        return Task.CompletedTask;
    }

    public Task<InferenceLedgerSnapshot?> GetSnapshotAsync(string executionKey, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(executionKey, out var entry))
                return Task.FromResult<InferenceLedgerSnapshot?>(null);
            return Task.FromResult<InferenceLedgerSnapshot?>(new InferenceLedgerSnapshot(
                executionKey,
                entry.Identity.ExtractionId,
                entry.Identity.EventId,
                entry.Identity.SourceHash,
                entry.State,
                entry.CallsRequested,
                entry.CallsCompleted,
                entry.LastError,
                entry.EncryptedPayload is { Length: > 0 }));
        }
    }
}

public sealed class SqlInferenceExecutionLedger(
    string connectionString,
    string keyMaterial,
    TimeProvider? clock = null) : IInferenceExecutionLedger
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly string _workerId = $"{Environment.MachineName}:{Environment.ProcessId}";

    public async Task<LedgerReservationOutcome> ReserveOrInspectAsync(
        InferenceExecutionIdentity identity,
        int maxProviderCallsPerJob,
        TimeSpan leaseDuration,
        CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var leaseUntil = now.Add(leaseDuration);

        try
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

            // Insert initial reservation if absent, then lock row FOR UPDATE
            await using (var insCmd = new NpgsqlCommand("""
                INSERT INTO inference_execution_ledger (
                    execution_key, extraction_id, event_id, note_id, note_version,
                    correlation_id, source_hash, requested_provider, model_deployment,
                    prompt_version, validator_version, lifecycle_state, lease_owner, lease_until, created_at, updated_at
                ) VALUES (
                    @key, @ext, @evt, @note, @ver,
                    @corr, @hash, @prov, @dep,
                    @prompt, @val, 'RECEIVED', NULL, NULL, @now, @now
                ) ON CONFLICT (execution_key) DO NOTHING;
                """, conn, tx))
            {
                insCmd.Parameters.AddWithValue("key", identity.ExecutionKey);
                insCmd.Parameters.AddWithValue("ext", identity.ExtractionId);
                insCmd.Parameters.AddWithValue("evt", (object?)identity.EventId ?? DBNull.Value);
                insCmd.Parameters.AddWithValue("note", (object?)identity.NoteId ?? DBNull.Value);
                insCmd.Parameters.AddWithValue("ver", (object?)identity.NoteVersion ?? DBNull.Value);
                insCmd.Parameters.AddWithValue("corr", identity.CorrelationId);
                insCmd.Parameters.AddWithValue("hash", identity.SourceHash);
                insCmd.Parameters.AddWithValue("prov", identity.RequestedProvider);
                insCmd.Parameters.AddWithValue("dep", (object?)identity.ModelDeployment ?? DBNull.Value);
                insCmd.Parameters.AddWithValue("prompt", identity.PromptVersion);
                insCmd.Parameters.AddWithValue("val", identity.ValidatorVersion);
                insCmd.Parameters.AddWithValue("now", now);
                await insCmd.ExecuteNonQueryAsync(ct);
            }

            string state;
            int callsReq, callsComp;
            string? lastError;
            byte[]? encryptedPayload;
            DateTimeOffset? existingLease;

            await using (var selCmd = new NpgsqlCommand("""
                SELECT lifecycle_state, provider_calls_requested, provider_calls_completed,
                       last_error_code, encrypted_candidate_payload, lease_until
                FROM inference_execution_ledger
                WHERE execution_key = @key
                FOR UPDATE;
                """, conn, tx))
            {
                selCmd.Parameters.AddWithValue("key", identity.ExecutionKey);
                await using var reader = await selCmd.ExecuteReaderAsync(ct);
                await reader.ReadAsync(ct);
                state = reader.GetString(0);
                callsReq = reader.GetInt32(1);
                callsComp = reader.GetInt32(2);
                lastError = reader.IsDBNull(3) ? null : reader.GetString(3);
                encryptedPayload = reader.IsDBNull(4) ? null : (byte[])reader.GetValue(4);
                existingLease = reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5);
            }

            if (state is InferenceLifecycleStates.Completed or InferenceLifecycleStates.Persisted)
            {
                await tx.CommitAsync(ct);
                return new LedgerReservationOutcome(LedgerReservationDecision.AlreadyCompleted, state, callsReq, callsComp);
            }

            if (state == InferenceLifecycleStates.ValidationRejected)
            {
                await tx.CommitAsync(ct);
                return new LedgerReservationOutcome(LedgerReservationDecision.BlockedTerminalRejection, state, callsReq, callsComp, null, lastError);
            }

            if (state is InferenceLifecycleStates.ResponseReceived
                or InferenceLifecycleStates.Validated
                or InferenceLifecycleStates.PersistenceRecoveryRequired)
            {
                FoundryExtraction? staged = null;
                try { staged = StagedPayloadProtector.Open(encryptedPayload, identity.ExecutionKey, keyMaterial); }
                catch (CryptographicException) { staged = null; }

                if (staged != null)
                {
                    await UpdateStateAsync(conn, tx, identity.ExecutionKey, state, lastError, _workerId, leaseUntil, now, ct);
                    await tx.CommitAsync(ct);
                    return new LedgerReservationOutcome(
                        LedgerReservationDecision.ResumeFromStagedResponse,
                        state,
                        callsReq,
                        callsComp,
                        staged,
                        lastError);
                }

                await UpdateStateAsync(conn, tx, identity.ExecutionKey, InferenceLifecycleStates.ManualReconciliationRequired, "STAGED_RESPONSE_UNAVAILABLE", null, null, now, ct);
                await tx.CommitAsync(ct);
                return new LedgerReservationOutcome(
                    LedgerReservationDecision.BlockedManualReconciliationRequired,
                    InferenceLifecycleStates.ManualReconciliationRequired,
                    callsReq,
                    callsComp,
                    null,
                    "STAGED_RESPONSE_UNAVAILABLE");
            }

            if (state == InferenceLifecycleStates.InferenceReserved)
            {
                if (existingLease.HasValue && existingLease.Value > now)
                {
                    await tx.CommitAsync(ct);
                    return new LedgerReservationOutcome(LedgerReservationDecision.BlockedConcurrentInFlight, state, callsReq, callsComp);
                }
                // Lease expired before MarkInferenceInFlightAsync (callsReq == 0 -> crash before inference): safe to reclaim below.
            }

            if (state == InferenceLifecycleStates.InferenceInFlight)
            {
                if (existingLease.HasValue && existingLease.Value > now)
                {
                    await tx.CommitAsync(ct);
                    return new LedgerReservationOutcome(LedgerReservationDecision.BlockedConcurrentInFlight, state, callsReq, callsComp);
                }

                await UpdateStateAsync(conn, tx, identity.ExecutionKey, InferenceLifecycleStates.ManualReconciliationRequired, "INFERENCE_OUTCOME_UNKNOWN", null, null, now, ct);
                await tx.CommitAsync(ct);
                return new LedgerReservationOutcome(
                    LedgerReservationDecision.BlockedManualReconciliationRequired,
                    InferenceLifecycleStates.ManualReconciliationRequired,
                    callsReq,
                    callsComp,
                    null,
                    "INFERENCE_OUTCOME_UNKNOWN");
            }

            if (state is InferenceLifecycleStates.InferenceOutcomeUnknown or InferenceLifecycleStates.ManualReconciliationRequired)
            {
                await UpdateStateAsync(conn, tx, identity.ExecutionKey, InferenceLifecycleStates.ManualReconciliationRequired, lastError ?? "MANUAL_RECONCILIATION_REQUIRED", null, null, now, ct);
                await tx.CommitAsync(ct);
                return new LedgerReservationOutcome(
                    LedgerReservationDecision.BlockedManualReconciliationRequired,
                    InferenceLifecycleStates.ManualReconciliationRequired,
                    callsReq,
                    callsComp,
                    null,
                    lastError ?? "MANUAL_RECONCILIATION_REQUIRED");
            }

            if (callsReq >= Math.Max(1, maxProviderCallsPerJob))
            {
                await UpdateStateAsync(conn, tx, identity.ExecutionKey, InferenceLifecycleStates.BlockedBudgetExceeded, "INFERENCE_BUDGET_EXCEEDED", null, null, now, ct);
                await tx.CommitAsync(ct);
                return new LedgerReservationOutcome(
                    LedgerReservationDecision.BlockedBudgetExceeded,
                    InferenceLifecycleStates.BlockedBudgetExceeded,
                    callsReq,
                    callsComp,
                    null,
                    "INFERENCE_BUDGET_EXCEEDED");
            }

            await UpdateStateAsync(conn, tx, identity.ExecutionKey, InferenceLifecycleStates.InferenceReserved, null, _workerId, leaseUntil, now, ct);
            await tx.CommitAsync(ct);
            return new LedgerReservationOutcome(
                LedgerReservationDecision.ProceedWithInference,
                InferenceLifecycleStates.InferenceReserved,
                callsReq,
                callsComp);
        }
        catch (PostgresException pgEx) when (pgEx.SqlState is "42P01" or "42703")
        {
            throw new StorageSchemaIncompatibleException($"Ledger schema missing ({pgEx.SqlState}).");
        }
        catch (NpgsqlException)
        {
            throw new StorageUnavailableException();
        }
    }

    public async Task MarkInferenceInFlightAsync(string executionKey, CancellationToken ct)
    {
        await ExecuteNonQueryAsync("""
            UPDATE inference_execution_ledger
            SET lifecycle_state = 'INFERENCE_IN_FLIGHT',
                provider_calls_requested = provider_calls_requested + 1,
                updated_at = @now
            WHERE execution_key = @key
              AND lifecycle_state NOT IN ('COMPLETED', 'VALIDATION_REJECTED');
            """, ct,
            ("key", executionKey),
            ("now", _clock.GetUtcNow()));
    }

    public async Task RecordResponseReceivedAsync(
        string executionKey,
        string executedProvider,
        FoundryExtraction response,
        CancellationToken ct)
    {
        byte[] sealedPayload = StagedPayloadProtector.Seal(response, executionKey, keyMaterial);
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            UPDATE inference_execution_ledger
            SET lifecycle_state = 'RESPONSE_RECEIVED',
                executed_provider = @prov,
                provider_calls_completed = provider_calls_completed + 1,
                prompt_tokens = @pt,
                completion_tokens = @ctok,
                total_tokens = @tt,
                encrypted_candidate_payload = @payload,
                last_error_code = NULL,
                updated_at = @now
            WHERE execution_key = @key;
            """, conn);
        cmd.Parameters.AddWithValue("key", executionKey);
        cmd.Parameters.AddWithValue("prov", executedProvider);
        cmd.Parameters.AddWithValue("pt", (object?)response.Attempt.PromptTokens ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ctok", (object?)response.Attempt.CompletionTokens ?? DBNull.Value);
        cmd.Parameters.AddWithValue("tt", (object?)response.Attempt.TotalTokens ?? DBNull.Value);
        cmd.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Bytea) { Value = sealedPayload });
        cmd.Parameters.AddWithValue("now", _clock.GetUtcNow());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task RecordValidationOutcomeAsync(string executionKey, bool accepted, string? errorCode, CancellationToken ct)
    {
        string state = accepted ? InferenceLifecycleStates.Validated : InferenceLifecycleStates.ValidationRejected;
        string sql = accepted
            ? """
              UPDATE inference_execution_ledger
              SET lifecycle_state = @state, last_error_code = @err, updated_at = @now
              WHERE execution_key = @key;
              """
            : """
              UPDATE inference_execution_ledger
              SET lifecycle_state = @state, last_error_code = @err, encrypted_candidate_payload = NULL, lease_owner = NULL, lease_until = NULL, updated_at = @now
              WHERE execution_key = @key;
              """;
        await ExecuteNonQueryAsync(sql, ct,
            ("key", executionKey),
            ("state", state),
            ("err", errorCode),
            ("now", _clock.GetUtcNow()));
    }

    public async Task RecordPersistenceFailureAsync(string executionKey, string errorCode, CancellationToken ct)
    {
        await ExecuteNonQueryAsync("""
            UPDATE inference_execution_ledger
            SET lifecycle_state = 'PERSISTENCE_RECOVERY_REQUIRED',
                last_error_code = @err,
                lease_owner = NULL,
                lease_until = NULL,
                updated_at = @now
            WHERE execution_key = @key;
            """, ct,
            ("key", executionKey),
            ("err", errorCode),
            ("now", _clock.GetUtcNow()));
    }

    public async Task RecordPreInferenceOrTransientFailureAsync(string executionKey, string errorCode, bool outcomeUnknown, CancellationToken ct)
    {
        string state = outcomeUnknown
            ? InferenceLifecycleStates.InferenceOutcomeUnknown
            : InferenceLifecycleStates.RetryablePreInferenceFailure;
        await ExecuteNonQueryAsync("""
            UPDATE inference_execution_ledger
            SET lifecycle_state = @state,
                last_error_code = @err,
                lease_owner = NULL,
                lease_until = NULL,
                updated_at = @now
            WHERE execution_key = @key;
            """, ct,
            ("key", executionKey),
            ("state", state),
            ("err", errorCode),
            ("now", _clock.GetUtcNow()));
    }

    public async Task MarkCompletedAsync(string executionKey, string executedProvider, CancellationToken ct)
    {
        await ExecuteNonQueryAsync("""
            UPDATE inference_execution_ledger
            SET lifecycle_state = 'COMPLETED',
                executed_provider = @prov,
                encrypted_candidate_payload = NULL,
                last_error_code = NULL,
                lease_owner = NULL,
                lease_until = NULL,
                updated_at = @now
            WHERE execution_key = @key;
            """, ct,
            ("key", executionKey),
            ("prov", executedProvider),
            ("now", _clock.GetUtcNow()));
    }

    public async Task<InferenceLedgerSnapshot?> GetSnapshotAsync(string executionKey, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT extraction_id, event_id, source_hash, lifecycle_state,
                   provider_calls_requested, provider_calls_completed,
                   last_error_code, encrypted_candidate_payload IS NOT NULL
            FROM inference_execution_ledger
            WHERE execution_key = @key;
            """, conn);
        cmd.Parameters.AddWithValue("key", executionKey);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;
        return new InferenceLedgerSnapshot(
            executionKey,
            reader.GetGuid(0),
            reader.IsDBNull(1) ? null : reader.GetGuid(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetInt32(4),
            reader.GetInt32(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.GetBoolean(7));
    }

    private static async Task UpdateStateAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string key,
        string state,
        string? lastError,
        string? leaseOwner,
        DateTimeOffset? leaseUntil,
        DateTimeOffset now,
        CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            UPDATE inference_execution_ledger
            SET lifecycle_state = @state,
                last_error_code = @err,
                lease_owner = @owner,
                lease_until = @until,
                updated_at = @now
            WHERE execution_key = @key;
            """, conn, tx);
        cmd.Parameters.AddWithValue("key", key);
        cmd.Parameters.AddWithValue("state", state);
        cmd.Parameters.AddWithValue("err", (object?)lastError ?? DBNull.Value);
        cmd.Parameters.AddWithValue("owner", (object?)leaseOwner ?? DBNull.Value);
        cmd.Parameters.AddWithValue("until", (object?)leaseUntil ?? DBNull.Value);
        cmd.Parameters.AddWithValue("now", now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task ExecuteNonQueryAsync(string sql, CancellationToken ct, params (string Name, object? Value)[] parameters)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (name, val) in parameters)
            cmd.Parameters.AddWithValue(name, val ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
