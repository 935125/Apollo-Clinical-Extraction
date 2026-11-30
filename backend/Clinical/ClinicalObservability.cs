using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace Apollo.Backend.Clinical;

/// <summary>
/// Wave 7 Clinically Safe Production Observability Registry.
/// Tracks operational, validation, provider-routing, quarantine, completeness, and ledger counters
/// plus p50/p95 extraction latency with ZERO raw PHI, patient identifiers, or clinical source text.
/// </summary>
public static class ClinicalObservability
{
    public static readonly Meter Meter = new("Apollo.ClinicalExtraction", "2.1.0");

    private static long _notesReceived;
    private static long _foundryInvocations;
    private static long _onnxInvocations;
    private static long _fallbackExecutions;
    private static long _inferenceFailures;
    private static long _attributeQuarantines;
    private static long _partialExtractions;
    private static long _omissionWarnings;
    private static long _schemaIncompatibilityBlocks;
    private static long _duplicateInferencePrevented;
    private static long _manualReconciliationBlocks;
    private static long _persistenceFailures;
    private static long _killSwitchBlocks;
    private static long _medicationsExtracted;
    private static long _investigationsExtracted;

    private static readonly ConcurrentQueue<double> RecentLatenciesMs = new();
    private const int MaxLatencySamples = 512;

    private static readonly Counter<long> NotesReceivedCounter = Meter.CreateCounter<long>("apollo.notes.received");
    private static readonly Counter<long> QuarantinedFactsCounter = Meter.CreateCounter<long>("apollo.validation.quarantined_facts");
    private static readonly Histogram<double> ExtractionLatencyHistogram = Meter.CreateHistogram<double>("apollo.extraction.duration_ms", "ms");

    public static void RecordNoteReceived() { Interlocked.Increment(ref _notesReceived); NotesReceivedCounter.Add(1); }
    public static void RecordProviderInvocation(string provider, bool isFallback)
    {
        if (provider.Contains("foundry", StringComparison.OrdinalIgnoreCase))
            Interlocked.Increment(ref _foundryInvocations);
        else
            Interlocked.Increment(ref _onnxInvocations);
        if (isFallback)
            Interlocked.Increment(ref _fallbackExecutions);
    }
    public static void RecordInferenceFailure() => Interlocked.Increment(ref _inferenceFailures);
    public static void RecordSchemaIncompatibility() => Interlocked.Increment(ref _schemaIncompatibilityBlocks);
    public static void RecordDuplicateInferencePrevented() => Interlocked.Increment(ref _duplicateInferencePrevented);
    public static void RecordManualReconciliationBlock() => Interlocked.Increment(ref _manualReconciliationBlocks);
    public static void RecordPersistenceFailure() => Interlocked.Increment(ref _persistenceFailures);
    public static void RecordKillSwitchBlock() => Interlocked.Increment(ref _killSwitchBlocks);

    public static void RecordCompletedExtraction(
        double durationMs,
        int medicationsCount,
        int investigationsCount,
        int quarantinedAttributesCount,
        bool isPartial,
        int omissionWarningsCount)
    {
        Interlocked.Add(ref _medicationsExtracted, medicationsCount);
        Interlocked.Add(ref _investigationsExtracted, investigationsCount);
        if (quarantinedAttributesCount > 0)
        {
            Interlocked.Add(ref _attributeQuarantines, quarantinedAttributesCount);
            QuarantinedFactsCounter.Add(quarantinedAttributesCount);
        }
        if (isPartial)
            Interlocked.Increment(ref _partialExtractions);
        if (omissionWarningsCount > 0)
            Interlocked.Add(ref _omissionWarnings, omissionWarningsCount);

        ExtractionLatencyHistogram.Record(durationMs);
        RecentLatenciesMs.Enqueue(durationMs);
        while (RecentLatenciesMs.Count > MaxLatencySamples && RecentLatenciesMs.TryDequeue(out _)) { }
    }

    public static object Snapshot(ExtractionOptions? options = null)
    {
        var samples = RecentLatenciesMs.ToArray();
        Array.Sort(samples);
        double Percentile(double p) => samples.Length == 0
            ? 0
            : Math.Round(samples[Math.Clamp((int)Math.Ceiling(p * samples.Length) - 1, 0, samples.Length - 1)], 2);

        return new
        {
            capturedAtUtc = DateTimeOffset.UtcNow,
            phiLogged = false,
            counters = new
            {
                notesReceived = Interlocked.Read(ref _notesReceived),
                foundryInvocations = Interlocked.Read(ref _foundryInvocations),
                onnxInvocations = Interlocked.Read(ref _onnxInvocations),
                fallbackExecutions = Interlocked.Read(ref _fallbackExecutions),
                inferenceFailures = Interlocked.Read(ref _inferenceFailures),
                attributeQuarantines = Interlocked.Read(ref _attributeQuarantines),
                partialExtractions = Interlocked.Read(ref _partialExtractions),
                omissionWarnings = Interlocked.Read(ref _omissionWarnings),
                schemaIncompatibilityBlocks = Interlocked.Read(ref _schemaIncompatibilityBlocks),
                duplicateInferencePrevented = Interlocked.Read(ref _duplicateInferencePrevented),
                manualReconciliationBlocks = Interlocked.Read(ref _manualReconciliationBlocks),
                persistenceFailures = Interlocked.Read(ref _persistenceFailures),
                killSwitchBlocks = Interlocked.Read(ref _killSwitchBlocks),
                medicationsExtracted = Interlocked.Read(ref _medicationsExtracted),
                investigationsExtracted = Interlocked.Read(ref _investigationsExtracted)
            },
            latencyMs = new
            {
                sampleCount = samples.Length,
                p50 = Percentile(0.50),
                p95 = Percentile(0.95)
            },
            killSwitches = options == null ? null : new
            {
                pauseAllExtractions = options.PauseAllExtractions,
                disableCloudInference = options.DisableCloudInference,
                blockHighRiskLocalFallback = options.BlockHighRiskLocalFallback
            }
        };
    }
}
