namespace Apollo.Backend.Clinical;

/// <summary>Per-host capacity; no unbounded queue of clinical notes or paid requests.</summary>
public sealed class ExtractionCapacity : IDisposable
{
    internal SemaphoreSlim Gate { get; } = new(4,4);
    public void Dispose()=>Gate.Dispose();
}
