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

// Sagas and the outbox must share a persistence, so the outbox runs in its own endpoint.
static class OutboxReplayScenario
{
    public static async Task<bool> Run(CancellationToken cancellationToken = default)
    {
        var storageDirectory = Path.Combine(Path.GetTempPath(), "nservicebus-learning-trimmed-outbox", Guid.NewGuid().ToString("N"));

        // The subscriber has no outbox, because an outbox would deduplicate the replayed event, which keeps its message id.
        var subscriberConfiguration = CreateConfiguration("TrimmedEndpoint.OutboxReplaySubscriber", storageDirectory);
        subscriberConfiguration.AddHandler<OrderAcceptedSubscriber>();
        subscriberConfiguration.AddMessageType<OrderAccepted>();

        var publisherConfiguration = CreateConfiguration("TrimmedEndpoint.OutboxReplayPublisher", storageDirectory);
        publisherConfiguration.UsePersistence<UndispatchedOutboxPersistence>();
        publisherConfiguration.EnableOutbox();
        // Replay resolves the stored event type name through this registration.
        publisherConfiguration.AddMessageType<OrderAccepted>();
        publisherConfiguration.AddHandler<AcceptOrderHandler>();
        publisherConfiguration.Pipeline.Register(new PublishedEventTypeRecorder(), "Records the event type of each dispatched multicast operation, including replayed ones");

        var subscriber = await Endpoint.Start(subscriberConfiguration, cancellationToken);
        var publisher = await Endpoint.Start(publisherConfiguration, cancellationToken);
        try
        {
            // The second message has the same id, so the outbox replays the stored publish instead of invoking the handler.
            var messageId = Guid.NewGuid().ToString();

            await publisher.Send<AcceptOrder>(new AcceptOrder { OrderId = "order-1" }, SendToSelf(messageId), cancellationToken);
            await WaitFor(() => OrderAcceptedSubscriber.Received == 1, cancellationToken);

            await publisher.Send<AcceptOrder>(new AcceptOrder { OrderId = "order-1" }, SendToSelf(messageId), cancellationToken);
            await WaitFor(() => OrderAcceptedSubscriber.Received == 2, cancellationToken);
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

        // The handler ran once, so the second multicast dispatch is the replay, whose event type the registry resolved from the stored name.
        if (AcceptOrderHandler.Invoked != 1 || OrderAcceptedSubscriber.Received != 2 ||
            PublishedEventTypeRecorder.ResolvedToOrderAccepted != 2 || PublishedEventTypeRecorder.ResolvedToOtherType != 0)
        {
            Console.Error.WriteLine($"AcceptOrderHandlerInvoked={AcceptOrderHandler.Invoked} OrderAcceptedReceived={OrderAcceptedSubscriber.Received} " +
                $"MulticastResolvedToOrderAccepted={PublishedEventTypeRecorder.ResolvedToOrderAccepted} MulticastResolvedToOtherType={PublishedEventTypeRecorder.ResolvedToOtherType}");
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

    static SendOptions SendToSelf(string messageId)
    {
        var options = new SendOptions();
        options.RouteToThisEndpoint();
        options.SetMessageId(messageId);
        return options;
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

public sealed class PublishedEventTypeRecorder : Behavior<IBatchDispatchContext>
{
    static int resolvedToOrderAccepted;
    static int resolvedToOtherType;

    public static int ResolvedToOrderAccepted => Volatile.Read(ref resolvedToOrderAccepted);

    public static int ResolvedToOtherType => Volatile.Read(ref resolvedToOtherType);

    public override Task Invoke(IBatchDispatchContext context, Func<Task> next)
    {
        foreach (var operation in context.Operations)
        {
            if (operation.AddressTag is not MulticastAddressTag multicast)
            {
                continue;
            }

            // The transport uses the hierarchy header when present, so only this check shows that routing got the intended type and its interfaces.
            if (multicast.MessageType == typeof(OrderAccepted) && Array.IndexOf(multicast.MessageType.GetInterfaces(), typeof(IOrderAccepted)) >= 0)
            {
                Interlocked.Increment(ref resolvedToOrderAccepted);
            }
            else
            {
                Interlocked.Increment(ref resolvedToOtherType);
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

// Keeps every outbox record undispatched, so a message with a known id replays its stored operations.
public sealed class UndispatchedOutboxPersistence : PersistenceDefinition, IPersistenceDefinitionFactory<UndispatchedOutboxPersistence>
{
    UndispatchedOutboxPersistence() => Supports<StorageType.Outbox, UndispatchedOutboxFeature>();

    static UndispatchedOutboxPersistence IPersistenceDefinitionFactory<UndispatchedOutboxPersistence>.Create() => new();
}

public sealed class UndispatchedOutboxFeature : Feature
{
    public UndispatchedOutboxFeature() => DependsOn<NServiceBus.Features.Outbox>();

    protected override void Setup(FeatureConfigurationContext context) => context.Services.AddSingleton<IOutboxStorage>(new UndispatchedOutboxStorage());
}

sealed class UndispatchedOutboxStorage : IOutboxStorage
{
    public Task<OutboxMessage?> Get(string messageId, ContextBag context, CancellationToken cancellationToken = default) =>
        Task.FromResult(messages.TryGetValue(messageId, out var message) ? message : null);

    public Task Store(OutboxMessage message, IOutboxTransaction transaction, ContextBag context, CancellationToken cancellationToken = default)
    {
        messages[message.MessageId] = message;
        return Task.CompletedTask;
    }

    public Task SetAsDispatched(string messageId, ContextBag context, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<IOutboxTransaction> BeginTransaction(ContextBag context, CancellationToken cancellationToken = default) =>
        Task.FromResult<IOutboxTransaction>(new NoOpOutboxTransaction());

    readonly ConcurrentDictionary<string, OutboxMessage> messages = new();

    sealed class NoOpOutboxTransaction : IOutboxTransaction
    {
        public Task Commit(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
