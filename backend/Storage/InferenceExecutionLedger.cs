// Durable inference execution ledger that enforces at-most-once / budget-capped paid LLM calls,
// lease-fenced state transitions, AES-256-GCM staged response recovery, and crash reconciliation in PostgreSQL.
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

// Canonical lifecycle state constants stored in inference_execution_ledger.lifecycle_state.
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

// Raised with HTTP 503 when required PostgreSQL tables or columns are absent (unapplied migrations).
public sealed class StorageSchemaIncompatibleException(string safeDiagnostic)
    : ClinicalExtractionException(
        "STORAGE_SCHEMA_INCOMPATIBLE",
        503,
        "Persistence schema is incompatible with the active clinical extraction runtime. Apply pending platform migrations before reading or executing extractions.")
{
    public string SafeDiagnostic { get; } = safeDiagnostic;
}

// Raised with HTTP 503 when PostgreSQL is unreachable or unconfigured.
public sealed class StorageUnavailableException()
    : ClinicalExtractionException(
        "STORAGE_UNAVAILABLE",
        503,
        "Clinical extraction storage is temporarily unavailable.");

// Deterministic identity for an inference job; hashes source text, provider, deployment, prompt, and validator versions.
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
    // Computes the SHA-256 source hash and deterministic execution key binding durable EMR events to config versions.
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

// Action returned by ReserveOrInspectAsync telling the caller whether to call the LLM, resume staged data, or block.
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

// Result of a ledger reservation attempt, including lease token and decrypted staged response when resuming.
public sealed record LedgerReservationOutcome(
    LedgerReservationDecision Decision,
    string LifecycleState,
    int ProviderCallsRequested,
    int ProviderCallsCompleted,
    FoundryExtraction? StagedResponse = null,
    string? LastErrorCode = null, string? LeaseToken = null);

// Read-only diagnostic projection of a ledger row (never exposes raw decrypted candidate payload).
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

// Coordinates lease-owned inference lifecycle transitions so concurrent retries never duplicate paid provider calls.
public interface IInferenceExecutionLedger
{
    Task<LedgerReservationOutcome> ReserveOrInspectAsync(
        InferenceExecutionIdentity identity,
        int maxProviderCallsPerJob,
        TimeSpan leaseDuration,
        CancellationToken ct);

    Task MarkInferenceInFlightAsync(string executionKey, CancellationToken ct, string? leaseToken = null);

    Task RecordResponseReceivedAsync(
        string executionKey,
        string executedProvider,
        FoundryExtraction response,
        CancellationToken ct, string? leaseToken = null);

    Task RecordValidationOutcomeAsync(
        string executionKey,
        bool accepted,
        string? errorCode,
        CancellationToken ct, string? leaseToken = null);

    Task RecordPersistenceFailureAsync(
        string executionKey,
        string errorCode,
        CancellationToken ct, string? leaseToken = null);

    Task RecordPreInferenceOrTransientFailureAsync(
        string executionKey,
        string errorCode,
        bool outcomeUnknown,
        CancellationToken ct, string? leaseToken = null);

    Task MarkCompletedAsync(
        string executionKey,
        string executedProvider,
        CancellationToken ct, string? leaseToken = null);

    Task<InferenceLedgerSnapshot?> GetSnapshotAsync(string executionKey, CancellationToken ct);
}

/// <summary>
/// Encrypts staged provider responses at rest in PostgreSQL using AES-256-GCM keyed from
/// non-logged process/configuration entropy plus execution identity AAD so staged responses
/// cannot be read without the runtime key or transplanted across execution keys.
/// </summary>
internal static class StagedPayloadProtector
{
    // Ephemeral per-process fallback key used only when no persistent key material is configured.
    private static readonly byte[] FallbackProcessKey = RandomNumberGenerator.GetBytes(32);

    // Derives one or more 256-bit keys (delimited by ';' or ',') to support seamless key rotation during decryption.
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

    // Encrypts a FoundryExtraction using AES-256-GCM with the primary key and executionKey as AAD (envelope: [ver=1][12B nonce][16B tag][ciphertext]).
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

    // Decrypts a v1 AES-256-GCM envelope by trying each key in the ring with executionKey as AAD; returns null if unreadable.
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

// PostgreSQL-backed implementation of IInferenceExecutionLedger using transaction advisory locks and FOR UPDATE row leases.
public sealed class SqlInferenceExecutionLedger(
    string connectionString,
    string keyMaterial,
    TimeProvider? clock = null) : IInferenceExecutionLedger
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;


    // Atomically inspects or reserves an execution key inside a ReadCommitted transaction using a job-level
    // advisory lock + row-level FOR UPDATE lock, preventing concurrent duplicate inference or budget bypass.
    public async Task<LedgerReservationOutcome> ReserveOrInspectAsync(
        InferenceExecutionIdentity identity,
        int maxProviderCallsPerJob,
        TimeSpan leaseDuration,
        CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var leaseUntil = now.Add(leaseDuration);
        string leaseToken=Guid.NewGuid().ToString("N");

        try
        {
            await using var conn = new NpgsqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

            // A rolling configuration/prompt change must not reset a durable job's paid-call budget or bypass its prior lease.
            await using(var jobLock=new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@identity,0))",conn,tx))
            {
                jobLock.Parameters.AddWithValue("identity","inference-ledger:"+identity.ExtractionId.ToString("D"));
                await jobLock.ExecuteNonQueryAsync(ct);
            }
            // Guard against a prior run for the same extractionId with different config/prompt/provider parameters.
            await using(var previous=new NpgsqlCommand("""
                SELECT lifecycle_state,provider_calls_requested,provider_calls_completed
                FROM inference_execution_ledger WHERE extraction_id=@id AND execution_key<>@key LIMIT 1
                """,conn,tx))
            {
                previous.Parameters.AddWithValue("id",identity.ExtractionId);previous.Parameters.AddWithValue("key",identity.ExecutionKey);
                await using var reader=await previous.ExecuteReaderAsync(ct);
                if(await reader.ReadAsync(ct))
                    return new(LedgerReservationDecision.BlockedManualReconciliationRequired,reader.GetString(0),reader.GetInt32(1),reader.GetInt32(2),null,"EXECUTION_CONFIGURATION_CHANGED");
            }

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

            // Lock the execution row to evaluate lifecycle state, lease expiry, staged payload, and call budget atomically.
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

            // If a provider response was already staged, resume validation/persistence from PostgreSQL instead of re-calling the LLM.
            if (state is InferenceLifecycleStates.ResponseReceived
                or InferenceLifecycleStates.Validated
                or InferenceLifecycleStates.PersistenceRecoveryRequired)
            {
                if(existingLease > now)
                {
                    await tx.CommitAsync(ct);
                    return new(LedgerReservationDecision.BlockedConcurrentInFlight,state,callsReq,callsComp);
                }
                FoundryExtraction? staged = null;
                try { staged = StagedPayloadProtector.Open(encryptedPayload, identity.ExecutionKey, keyMaterial); }
                catch (Exception error) when(error is CryptographicException or JsonException) { staged = null; }

                if (staged != null)
                {
                    await UpdateStateAsync(conn, tx, identity.ExecutionKey, state, lastError, leaseToken, leaseUntil, now, ct);
                    await tx.CommitAsync(ct);
                    return new LedgerReservationOutcome(
                        LedgerReservationDecision.ResumeFromStagedResponse,
                        state,
                        callsReq,
                        callsComp,
                        staged,
                        lastError,leaseToken);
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

            // An expired INFERENCE_IN_FLIGHT lease means the worker crashed mid-call; require manual reconciliation rather than double-billing.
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

            // Enforce the per-job paid provider call cap before granting a fresh reservation lease.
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

            await UpdateStateAsync(conn, tx, identity.ExecutionKey, InferenceLifecycleStates.InferenceReserved, null, leaseToken, leaseUntil, now, ct);
            await tx.CommitAsync(ct);
            return new LedgerReservationOutcome(
                LedgerReservationDecision.ProceedWithInference,
                InferenceLifecycleStates.InferenceReserved,
                callsReq,
                callsComp,LeaseToken:leaseToken);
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

    // Transitions a leased reservation to INFERENCE_IN_FLIGHT and increments provider_calls_requested immediately before calling the provider.
    public async Task MarkInferenceInFlightAsync(string executionKey, CancellationToken ct, string? leaseToken = null)
    {
        await ExecuteNonQueryAsync("""
            UPDATE inference_execution_ledger
            SET lifecycle_state = 'INFERENCE_IN_FLIGHT',
                provider_calls_requested = provider_calls_requested + 1,
                updated_at = @now
            WHERE execution_key = @key
              AND lifecycle_state IN ('INFERENCE_RESERVED','RESPONSE_RECEIVED') AND lease_owner=@lease AND lease_until>@now;
            """, ct,
            ("key", executionKey),
            ("lease",leaseToken),
            ("now", _clock.GetUtcNow()));
    }

    // Persists the encrypted provider response and token counts under the active lease so downstream crashes can recover without re-inference.
    public async Task RecordResponseReceivedAsync(
        string executionKey,
        string executedProvider,
        FoundryExtraction response,
        CancellationToken ct, string? leaseToken = null)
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
            WHERE execution_key = @key AND lease_owner=@lease;
            """, conn);
        cmd.Parameters.AddWithValue("key", executionKey);
        cmd.Parameters.AddWithValue("lease",leaseToken ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("prov", executedProvider);
        cmd.Parameters.AddWithValue("pt", (object?)response.Attempt.PromptTokens ?? DBNull.Value);
        cmd.Parameters.AddWithValue("ctok", (object?)response.Attempt.CompletionTokens ?? DBNull.Value);
        cmd.Parameters.AddWithValue("tt", (object?)response.Attempt.TotalTokens ?? DBNull.Value);
        cmd.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Bytea) { Value = sealedPayload });
        cmd.Parameters.AddWithValue("now", _clock.GetUtcNow());
        if(await cmd.ExecuteNonQueryAsync(ct)!=1) throw LeaseLost();
    }

    // Marks the staged response as Validated (keeping staged bytes for persistence) or terminally ValidationRejected (purging staged bytes and lease).
    public async Task RecordValidationOutcomeAsync(string executionKey, bool accepted, string? errorCode, CancellationToken ct, string? leaseToken = null)
    {
        string state = accepted ? InferenceLifecycleStates.Validated : InferenceLifecycleStates.ValidationRejected;
        string sql = accepted
            ? """
              UPDATE inference_execution_ledger
              SET lifecycle_state = @state, last_error_code = @err, updated_at = @now
              WHERE execution_key = @key AND lease_owner=@lease;
              """
            : """
              UPDATE inference_execution_ledger
              SET lifecycle_state = @state, last_error_code = @err, encrypted_candidate_payload = NULL, lease_owner = NULL, lease_until = NULL, updated_at = @now
              WHERE execution_key = @key AND lease_owner=@lease;
              """;
        await ExecuteNonQueryAsync(sql, ct,
            ("key", executionKey),
            ("lease",leaseToken),
            ("state", state),
            ("err", errorCode),
            ("now", _clock.GetUtcNow()));
    }

    // Releases the lease while retaining the encrypted staged payload so a subsequent attempt can retry DB persistence without another LLM call.
    public async Task RecordPersistenceFailureAsync(string executionKey, string errorCode, CancellationToken ct, string? leaseToken = null)
    {
        await ExecuteNonQueryAsync("""
            UPDATE inference_execution_ledger
            SET lifecycle_state = 'PERSISTENCE_RECOVERY_REQUIRED',
                last_error_code = @err,
                lease_owner = NULL,
                lease_until = NULL,
                updated_at = @now
            WHERE execution_key = @key AND lease_owner=@lease;
            """, ct,
            ("key", executionKey),
            ("lease",leaseToken),
            ("err", errorCode),
            ("now", _clock.GetUtcNow()));
    }

    // Records a failure before/during provider invocation; outcomeUnknown=true forces manual reconciliation instead of automatic retry.
    public async Task RecordPreInferenceOrTransientFailureAsync(string executionKey, string errorCode, bool outcomeUnknown, CancellationToken ct, string? leaseToken = null)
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
            WHERE execution_key = @key AND lease_owner=@lease;
            """, ct,
            ("key", executionKey),
            ("lease",leaseToken),
            ("state", state),
            ("err", errorCode),
            ("now", _clock.GetUtcNow()));
    }

    // Marks the job terminally COMPLETED, purging the staged encrypted payload and releasing the lease (idempotent if already COMPLETED).
    public async Task MarkCompletedAsync(string executionKey, string executedProvider, CancellationToken ct, string? leaseToken = null)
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
            WHERE execution_key = @key AND (@lease::text IS NULL OR lease_owner=@lease OR lifecycle_state='COMPLETED');
            """, ct,
            ("key", executionKey),
            ("lease",leaseToken),
            ("prov", executedProvider),
            ("now", _clock.GetUtcNow()));
    }

    // Reads the current ledger metadata snapshot for observability and test assertions.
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

    // Updates lifecycle state, error code, and lease fields within an active ReserveOrInspectAsync transaction.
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

    // Executes a lease-fenced UPDATE and throws 409 INFERENCE_LEASE_LOST if another worker took ownership (row count != 1).
    private async Task ExecuteNonQueryAsync(string sql, CancellationToken ct, params (string Name, object? Value)[] parameters)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (name, val) in parameters)
            cmd.Parameters.AddWithValue(name, val ?? DBNull.Value);
        int changed=await cmd.ExecuteNonQueryAsync(ct);
        if(changed!=1 && !(sql.Contains("@lease::text IS NULL",StringComparison.Ordinal) && parameters.Any(p=>p.Name=="lease" && p.Value is null)))throw LeaseLost();
    }
    private static ClinicalExtractionException LeaseLost()=>new("INFERENCE_LEASE_LOST",409,"Another execution owns this job. Check the saved status; no new provider request was permitted.");
}
