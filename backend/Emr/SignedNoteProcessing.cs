using Apollo.Backend.Security;

namespace Apollo.Backend.Emr;

public static class SignedNoteProcessing
{
    public static bool Enabled(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!configuration.GetValue("Emr:Messaging:WorkerEnabled", false)) return false;
        string mode = configuration["Emr:Messaging:Mode"] ?? "Disabled";
        if (mode is not ("Simulated" or "AzureServiceBus") || mode == "Simulated" && !environment.IsDevelopment())
            throw new InvalidOperationException("Enabled signed-note processing requires a supported broker; simulation is Development-only.");
        if (!environment.IsDevelopment() && (!configuration.GetValue("Emr:Messaging:ProcessingApproved", false)
            || string.IsNullOrWhiteSpace(configuration["Emr:Messaging:ApprovalReference"])))
            throw new InvalidOperationException("Production signed-note processing requires explicit institutional processing approval.");
        return true;
    }
}

public interface IEmrEventConsumer
{
    Task<ConsumerOutcome> Process(ClinicalNoteSigned message, CancellationToken ct);
}

public interface INoteOutbox
{
    Task<List<OutboxClaim>> Claim(CancellationToken ct);
    Task Publication(OutboxClaim claim, bool acknowledged, CancellationToken ct);
    Task<List<ClinicalNoteSigned>> Recover(CancellationToken ct);
}

public sealed class DurableNoteOutbox(EmrStore store) : INoteOutbox
{
    public Task<List<OutboxClaim>> Claim(CancellationToken ct) => store.Claim(ct);
    public async Task Publication(OutboxClaim claim, bool acknowledged, CancellationToken ct) => await store.Publication(claim, acknowledged, ct);
    public async Task<List<ClinicalNoteSigned>> Recover(CancellationToken ct)
    {
        await using var c = await store.Open(ct);
        return await EmrStore.Query<ClinicalNoteSigned>(c, """
            SELECT jsonb_build_object('eventId',event_id,'eventType',event_type,'schemaVersion',schema_version,
              'noteId',note_id,'noteVersion',note_version,'correlationId',correlation_id,'occurredAtUtc',occurred_at)
            FROM emr_outbox_events o WHERE published_at IS NOT NULL
              AND processing_status NOT IN ('Failed','Needs Review','Completed')
              AND NOT EXISTS(SELECT 1 FROM emr_processed_messages m WHERE m.event_id=o.event_id)
            ORDER BY occurred_at,event_id LIMIT 256
            """, ct);
    }
}
