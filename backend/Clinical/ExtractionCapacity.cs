// Bounded concurrency gate limiting simultaneous in-flight clinical extractions per host instance.
namespace Apollo.Backend.Clinical;

/// <summary>Per-host capacity; no unbounded queue of clinical notes or paid requests.</summary>
public sealed class ExtractionCapacity : IDisposable
{
    // Caps concurrent extractions at 4 so burst requests fail fast with 503 instead of queueing unbounded paid calls.
    internal SemaphoreSlim Gate { get; } = new(4,4);
    public void Dispose()=>Gate.Dispose();
}
