using System.Collections.Concurrent;
namespace Apollo.Backend.Exports;
public sealed class InMemoryClinicalExportAudit : IClinicalExportAudit
{
    public readonly ConcurrentQueue<ExportAuditRecord> Records = new();
    public Task Record(ExportAuditRecord record, CancellationToken ct) { ct.ThrowIfCancellationRequested(); Records.Enqueue(record); return Task.CompletedTask; }
}
