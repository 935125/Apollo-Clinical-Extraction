using Apollo.Backend.Emr;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Apollo.Backend.Tests;

public sealed class RemediationWorkerTests
{
    private sealed class SyntheticOutbox : INoteOutbox
    {
        public ClinicalNoteSigned Event { get; } = new(Guid.NewGuid(), "ClinicalNoteSigned", 1, Guid.NewGuid(), 1, Guid.NewGuid(), DateTimeOffset.UtcNow);
        public bool Published;
        public bool Completed;
        public int Claims;
        public Task<List<OutboxClaim>> Claim(CancellationToken ct)
        {
            Interlocked.Increment(ref Claims);
            return Task.FromResult(Published ? new List<OutboxClaim>() : [new(Event, Guid.NewGuid(), 1)]);
        }
        public Task Publication(OutboxClaim claim, bool acknowledged, CancellationToken ct) { Published = acknowledged; return Task.CompletedTask; }
        public Task<List<ClinicalNoteSigned>> Recover(CancellationToken ct) => Task.FromResult(Published && !Completed ? new List<ClinicalNoteSigned> { Event } : []);
    }
    private sealed class Consumer(SyntheticOutbox outbox) : IEmrEventConsumer
    {
        public int Calls;
        public readonly TaskCompletionSource Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<ConsumerOutcome> Process(ClinicalNoteSigned message, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested(); Assert.Equal(outbox.Event.EventId, message.EventId);
            if (Interlocked.Increment(ref Calls) == 1) return Task.FromResult(ConsumerOutcome.Retry);
            outbox.Completed = true; Finished.TrySetResult(); return Task.FromResult(ConsumerOutcome.Completed);
        }
    }

    [Fact]
    public async Task HostedWorkerPublishesRetriesRecoversAndStopsWithoutExternalServices()
    {
        var outbox = new SyntheticOutbox(); var consumer = new Consumer(outbox);
        var services = new ServiceCollection(); services.AddSingleton<INoteOutbox>(outbox);
        services.AddSingleton<INoteBroker, SimulatedNoteBroker>(); services.AddScoped<IEmrEventConsumer>(_ => consumer);
        using var provider = services.BuildServiceProvider();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Emr:Messaging:WorkerEnabled"] = "true", ["Emr:Messaging:Mode"] = "Simulated",
            ["Emr:Messaging:InferenceEnabled"] = "true", ["Emr:Messaging:PollIntervalMilliseconds"] = "100"
        }).Build();
        var environment = new HostApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Development" }).Environment;
        using var worker = new EmrMessagingService(provider, config, environment, NullLogger<EmrMessagingService>.Instance);
        await worker.StartAsync(default);
        await consumer.Finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3)); await worker.StopAsync(stop.Token);
        Assert.True(outbox.Published); Assert.True(outbox.Completed); Assert.Equal(2, consumer.Calls);
        // A new worker sees the same durable state and cannot recreate a completed event.
        using var restarted = new EmrMessagingService(provider, config, environment, NullLogger<EmrMessagingService>.Instance);
        await restarted.StartAsync(default); await restarted.StopAsync(stop.Token);
        Assert.Equal(2, consumer.Calls);
    }

    [Fact]
    public async Task DisabledWorkerDoesNotResolveDatabaseOrBrokerAndProductionRequiresApproval()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        var host = new HostApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Production" });
        var config = new ConfigurationBuilder().Build();
        using var worker = new EmrMessagingService(provider, config, host.Environment, NullLogger<EmrMessagingService>.Instance);
        await worker.StartAsync(default); await worker.StopAsync(default);
        var unapproved = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Emr:Messaging:WorkerEnabled"] = "true", ["Emr:Messaging:Mode"] = "AzureServiceBus" }).Build();
        Assert.Throws<InvalidOperationException>(() => SignedNoteProcessing.Enabled(unapproved, host.Environment));
        var simulated = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Emr:Messaging:WorkerEnabled"] = "true", ["Emr:Messaging:Mode"] = "Simulated", ["Emr:Messaging:ProcessingApproved"] = "true", ["Emr:Messaging:ApprovalReference"] = "SYNTHETIC" }).Build();
        Assert.Throws<InvalidOperationException>(() => SignedNoteProcessing.Enabled(simulated, host.Environment));
    }

    [Fact]
    public async Task DuplicateSimulatedDeliveriesHaveOnePendingItem()
    {
        var broker = new SimulatedNoteBroker(); var message = new SyntheticOutbox().Event;
        await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => broker.Publish(message, default)));
        Assert.True(broker.Messages.Reader.TryRead(out var received)); Assert.Equal(message, received);
        Assert.False(broker.Messages.Reader.TryRead(out _));
    }
}
