using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using NServiceBus.Extensibility;
using NServiceBus.Features;
using NServiceBus.Outbox;
using NServiceBus.Persistence;
using NServiceBus.Pipeline;
using NServiceBus.Routing;

// Sagas and the outbox must share a persistence, so the outbox runs in its own endpoints.
static class OutboxReplayScenario
{
    public static async Task<bool> Run(CancellationToken cancellationToken = default)
    {
        var storageDirectory = Path.Combine(Path.GetTempPath(), "nservicebus-learning-trimmed-outbox", Guid.NewGuid().ToString("N"));

        // The Learning transport routes events to subscribers of their interfaces; other transports can require configuration for that.
        var subscriberConfiguration = CreateConfiguration("TrimmedEndpoint.OutboxReplaySubscriber", storageDirectory);
        subscriberConfiguration.AddHandler<OrderAcceptedSubscriber>();
        subscriberConfiguration.AddMessageType<OrderAccepted>();

        var publisherConfiguration = CreateConfiguration("TrimmedEndpoint.OutboxReplayPublisher", storageDirectory);
        publisherConfiguration.UsePersistence<InMemoryOutboxPersistence>();
        publisherConfiguration.EnableOutbox();
        // Replay resolves the stored event type name through this registration.
        publisherConfiguration.AddMessageType<OrderAccepted>();
        publisherConfiguration.AddHandler<AcceptOrderHandler>();
        // The retry finds the stored, undispatched outbox record and dispatches its operations without invoking the handler.
        publisherConfiguration.Recoverability()
            .Immediate(immediate => immediate.NumberOfRetries(1))
            .Delayed(delayed => delayed.NumberOfRetries(0));
        publisherConfiguration.Pipeline.Register(new FailFirstDispatchBehavior(), "Fails the first dispatch of the published event and records the event type of the replayed dispatch");

        var subscriber = await Endpoint.Start(subscriberConfiguration, cancellationToken);
        var publisher = await Endpoint.Start(publisherConfiguration, cancellationToken);
        try
        {
            var options = new SendOptions();
            options.RouteToThisEndpoint();
            await publisher.Send<AcceptOrder>(new AcceptOrder { OrderId = "order-1" }, options, cancellationToken);

            await WaitFor(() => OrderAcceptedSubscriber.Received >= 1, cancellationToken);
            // A second delivery would show up here.
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
        finally
        {
            await publisher.Stop(cancellationToken);
            await subscriber.Stop(cancellationToken);
        }

        try
        {
            Directory.Delete(storageDirectory, recursive: true);
        }
        catch (IOException)
        {
        }

        // Only the outbox replay dispatches without invoking the handler again, so the replayed multicast operation was built from the stored event type name.
        if (AcceptOrderHandler.Invoked != 1 ||
            FailFirstDispatchBehavior.FailedFirstDispatches != 1 ||
            FailFirstDispatchBehavior.ReplayedOrderAccepted != 1 ||
            FailFirstDispatchBehavior.ReplayedOtherType != 0 ||
            OrderAcceptedSubscriber.Received != 1)
        {
            Console.Error.WriteLine(
                $"AcceptOrderHandlerInvoked={AcceptOrderHandler.Invoked} FailedFirstDispatches={FailFirstDispatchBehavior.FailedFirstDispatches} " +
                $"ReplayedOrderAccepted={FailFirstDispatchBehavior.ReplayedOrderAccepted} ReplayedOtherType={FailFirstDispatchBehavior.ReplayedOtherType} " +
                $"OrderAcceptedReceived={OrderAcceptedSubscriber.Received}");
            return false;
        }

        Console.WriteLine("OUTBOX-REPLAY-SUCCESS");
        return true;
    }

    static EndpointConfiguration CreateConfiguration(string endpointName, string storageDirectory)
    {
        var configuration = new EndpointConfiguration(endpointName);
        configuration.AssemblyScanner().Disable = true;
        configuration.UseSerialization<SystemJsonSerializer>().Options(new JsonSerializerOptions
        {
            TypeInfoResolver = OutboxReplayJsonContext.Default
        });
        var transport = configuration.UseTransport<LearningTransport>();
        transport.StorageDirectory(storageDirectory);
        transport.Transactions(TransportTransactionMode.ReceiveOnly);
        return configuration;
    }

    static async Task WaitFor(Func<bool> condition, CancellationToken cancellationToken)
    {
        for (var i = 0; i < 150 && !condition(); i++)
        {
            await Task.Delay(100, cancellationToken);
        }
    }
}

[Handler]
public class AcceptOrderHandler : IHandleMessages<AcceptOrder>
{
    static int invoked;

    public static int Invoked => Volatile.Read(ref invoked);

    public Task Handle(AcceptOrder message, IMessageHandlerContext context)
    {
        Interlocked.Increment(ref invoked);
        return context.Publish<OrderAccepted>(new OrderAccepted { OrderId = message.OrderId });
    }
}

// Throws before the first dispatch reaches the transport, so the outbox keeps the record undispatched until the retry replays it.
public sealed class FailFirstDispatchBehavior : Behavior<IBatchDispatchContext>
{
    static int dispatchAttempts;
    static int failedFirstDispatches;
    static int replayedOrderAccepted;
    static int replayedOtherType;

    public static int FailedFirstDispatches => Volatile.Read(ref failedFirstDispatches);

    public static int ReplayedOrderAccepted => Volatile.Read(ref replayedOrderAccepted);

    public static int ReplayedOtherType => Volatile.Read(ref replayedOtherType);

    public override Task Invoke(IBatchDispatchContext context, Func<Task> next)
    {
        var multicastOperations = context.Operations.Select(operation => operation.AddressTag).OfType<MulticastAddressTag>().ToArray();
        if (multicastOperations.Length == 0)
        {
            return next();
        }

        if (Interlocked.Increment(ref dispatchAttempts) == 1)
        {
            Interlocked.Increment(ref failedFirstDispatches);
            throw new InvalidOperationException("Simulated failure of the first dispatch.");
        }

        foreach (var multicast in multicastOperations)
        {
            // The transport uses the hierarchy header when present, so only this check shows that routing got the intended type and its interfaces.
            if (multicast.MessageType == typeof(OrderAccepted) && Array.IndexOf(multicast.MessageType.GetInterfaces(), typeof(IOrderAccepted)) >= 0)
            {
                Interlocked.Increment(ref replayedOrderAccepted);
            }
            else
            {
                Interlocked.Increment(ref replayedOtherType);
            }
        }

        return next();
    }
}

[Handler]
public class OrderAcceptedSubscriber : IHandleMessages<IOrderAccepted>
{
    static int received;

    public static int Received => Volatile.Read(ref received);

    public Task Handle(IOrderAccepted message, IMessageHandlerContext context)
    {
        Interlocked.Increment(ref received);
        return Task.CompletedTask;
    }
}

public class AcceptOrder : ICommand
{
    public string OrderId { get; set; } = string.Empty;
}

public interface IOrderAccepted : IEvent
{
    string OrderId { get; }
}

public class OrderAccepted : IOrderAccepted
{
    public string OrderId { get; set; } = string.Empty;
}

[JsonSerializable(typeof(AcceptOrder))]
[JsonSerializable(typeof(OrderAccepted))]
public partial class OutboxReplayJsonContext : JsonSerializerContext
{
}

public sealed class InMemoryOutboxPersistence : PersistenceDefinition, IPersistenceDefinitionFactory<InMemoryOutboxPersistence>
{
    InMemoryOutboxPersistence() => Supports<StorageType.Outbox, InMemoryOutboxFeature>();

    static InMemoryOutboxPersistence IPersistenceDefinitionFactory<InMemoryOutboxPersistence>.Create() => new();
}

public sealed class InMemoryOutboxFeature : Feature
{
    public InMemoryOutboxFeature() => DependsOn<NServiceBus.Features.Outbox>();

    protected override void Setup(FeatureConfigurationContext context) => context.Services.AddSingleton<IOutboxStorage>(new InMemoryOutboxStorage());
}

sealed class InMemoryOutboxStorage : IOutboxStorage
{
    public Task<OutboxMessage?> Get(string messageId, ContextBag context, CancellationToken cancellationToken = default) =>
        Task.FromResult(records.TryGetValue(messageId, out var record) ? record : null);

    public Task Store(OutboxMessage message, IOutboxTransaction transaction, ContextBag context, CancellationToken cancellationToken = default)
    {
        ((InMemoryOutboxTransaction)transaction).Enlist(() => records.TryAdd(message.MessageId, message));
        return Task.CompletedTask;
    }

    // A dispatched record has no operations left to replay.
    public Task SetAsDispatched(string messageId, ContextBag context, CancellationToken cancellationToken = default)
    {
        records[messageId] = new OutboxMessage(messageId, []);
        return Task.CompletedTask;
    }

    public Task<IOutboxTransaction> BeginTransaction(ContextBag context, CancellationToken cancellationToken = default) =>
        Task.FromResult<IOutboxTransaction>(new InMemoryOutboxTransaction());

    readonly ConcurrentDictionary<string, OutboxMessage> records = new();

    sealed class InMemoryOutboxTransaction : IOutboxTransaction
    {
        public void Enlist(Action action) => actions.Add(action);

        public Task Commit(CancellationToken cancellationToken = default)
        {
            foreach (var action in actions)
            {
                action();
            }

            return Task.CompletedTask;
        }

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        readonly List<Action> actions = [];
    }
}
