using System.Collections.Concurrent;
using System.Text.Json;
using Apollo.Backend.Clinical;

namespace Apollo.Backend.Storage;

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
        public string? LeaseToken { get; set; }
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
                    LeaseUntil = now.Add(leaseDuration),LeaseToken=Guid.NewGuid().ToString("N")
                };
                _entries[identity.ExecutionKey] = entry;
                return Task.FromResult(new LedgerReservationOutcome(
                    LedgerReservationDecision.ProceedWithInference,
                    entry.State,
                    0,
                    0,LeaseToken:entry.LeaseToken));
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
                if(entry.LeaseUntil>now) return Task.FromResult(new LedgerReservationOutcome(LedgerReservationDecision.BlockedConcurrentInFlight,entry.State,entry.CallsRequested,entry.CallsCompleted));
                var staged = StagedPayloadProtector.Open(entry.EncryptedPayload, identity.ExecutionKey, keyMaterial);
                if (staged != null)
                {
                    entry.LeaseUntil = now.Add(leaseDuration);entry.LeaseToken=Guid.NewGuid().ToString("N");
                    return Task.FromResult(new LedgerReservationOutcome(
                        LedgerReservationDecision.ResumeFromStagedResponse,
                        entry.State,
                        entry.CallsRequested,
                        entry.CallsCompleted,
                        staged,
                        entry.LastError,entry.LeaseToken));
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
            entry.LeaseUntil = now.Add(leaseDuration);entry.LeaseToken=Guid.NewGuid().ToString("N");
            return Task.FromResult(new LedgerReservationOutcome(
                LedgerReservationDecision.ProceedWithInference,
                entry.State,
                entry.CallsRequested,
                entry.CallsCompleted,LeaseToken:entry.LeaseToken));
        }
    }

    public Task MarkInferenceInFlightAsync(string executionKey, CancellationToken ct, string? leaseToken = null)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(executionKey, out var entry) && entry.LeaseToken==leaseToken && leaseToken is not null)
            {
                if(entry.LeaseUntil<=_clock.GetUtcNow() || entry.State is not (InferenceLifecycleStates.InferenceReserved or InferenceLifecycleStates.ResponseReceived))
                    throw new ClinicalExtractionException("INFERENCE_LEASE_LOST",409,"Execution lease lost.");
                entry.State = InferenceLifecycleStates.InferenceInFlight;
                entry.CallsRequested++;
            }
            else throw new ClinicalExtractionException("INFERENCE_LEASE_LOST",409,"Execution lease lost.");
        }
        return Task.CompletedTask;
    }

    public Task RecordResponseReceivedAsync(string executionKey, string executedProvider, FoundryExtraction response, CancellationToken ct, string? leaseToken = null)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(executionKey, out var entry) && entry.LeaseToken==leaseToken && leaseToken is not null)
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
            else throw new ClinicalExtractionException("INFERENCE_LEASE_LOST",409,"Execution lease lost.");
        }
        return Task.CompletedTask;
    }

    public Task RecordValidationOutcomeAsync(string executionKey, bool accepted, string? errorCode, CancellationToken ct, string? leaseToken = null)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(executionKey, out var entry) && entry.LeaseToken==leaseToken && leaseToken is not null)
            {
                entry.State = accepted ? InferenceLifecycleStates.Validated : InferenceLifecycleStates.ValidationRejected;
                entry.LastError = errorCode;
                if (!accepted) entry.EncryptedPayload = null;
            }
            else throw new ClinicalExtractionException("INFERENCE_LEASE_LOST",409,"Execution lease lost.");
        }
        return Task.CompletedTask;
    }

    public Task RecordPersistenceFailureAsync(string executionKey, string errorCode, CancellationToken ct, string? leaseToken = null)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(executionKey, out var entry) && entry.LeaseToken==leaseToken && leaseToken is not null)
            {
                entry.State = InferenceLifecycleStates.PersistenceRecoveryRequired;
                entry.LastError = errorCode;
                entry.LeaseUntil = null;
            }
            else throw new ClinicalExtractionException("INFERENCE_LEASE_LOST",409,"Execution lease lost.");
        }
        return Task.CompletedTask;
    }

    public Task RecordPreInferenceOrTransientFailureAsync(string executionKey, string errorCode, bool outcomeUnknown, CancellationToken ct, string? leaseToken = null)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(executionKey, out var entry) && entry.LeaseToken==leaseToken && leaseToken is not null)
            {
                entry.State = outcomeUnknown
                    ? InferenceLifecycleStates.InferenceOutcomeUnknown
                    : InferenceLifecycleStates.RetryablePreInferenceFailure;
                entry.LastError = errorCode;
                entry.LeaseUntil = null;
            }
            else throw new ClinicalExtractionException("INFERENCE_LEASE_LOST",409,"Execution lease lost.");
        }
        return Task.CompletedTask;
    }

    public Task MarkCompletedAsync(string executionKey, string executedProvider, CancellationToken ct, string? leaseToken = null)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(executionKey, out var entry) && (leaseToken is null || entry.LeaseToken==leaseToken || entry.State==InferenceLifecycleStates.Completed))
            {
                entry.State = InferenceLifecycleStates.Completed;
                entry.ExecutedProvider = executedProvider;
                entry.EncryptedPayload = null;
                entry.LastError = null;
                entry.LeaseUntil = null;
            }
            else if(leaseToken is not null) throw new ClinicalExtractionException("INFERENCE_LEASE_LOST",409,"Execution lease lost.");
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

