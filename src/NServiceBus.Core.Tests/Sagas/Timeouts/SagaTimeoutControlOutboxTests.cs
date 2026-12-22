#nullable enable

#pragma warning disable CS0618 // The test starts a self-hosted endpoint to observe the processing of control commands

namespace NServiceBus.Core.Tests.Sagas.Timeouts;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NServiceBus.Configuration.AdvancedExtensibility;
using NServiceBus.Extensibility;
using NServiceBus.Features;
using NServiceBus.Outbox;
using NServiceBus.Persistence;
using NServiceBus.Routing;
using NServiceBus.Sagas;
using NServiceBus.Transport;
using TransportOperation = NServiceBus.Transport.TransportOperation;
using NUnit.Framework;

/// <summary>
/// Runs control commands through the real receive pipeline with an outbox and a persistence that picks storage per message.
/// </summary>
[TestFixture]
public class SagaTimeoutControlOutboxTests
{
    [Test]
    public async Task Should_apply_the_routing_before_the_outbox_opens_and_apply_a_redelivered_command_once([Values] bool strictMode)
    {
        LogQueue.Clear();
        var directory = Path.Combine(Path.GetTempPath(), "saga-timeouts-outbox", Guid.NewGuid().ToString("N"));
        try
        {
            var configuration = new EndpointConfiguration("OutboxEndpoint");
            configuration.UseSerialization<SystemJsonSerializer>();
            configuration.AssemblyScanner().Disable = true;
            configuration.AddSaga<OutboxSaga>();
            if (strictMode)
            {
                // what a trimmed or AOT published endpoint runs with: only types registered up front have metadata
                configuration.GetSettings().Get<NServiceBus.AssemblyScanningComponent.Configuration>().StrictRegisteredOnlyMode = true;
                var messageMetadataRegistry = configuration.GetSettings().GetOrCreate<NServiceBus.Unicast.Messages.MessageMetadataRegistry>();
                messageMetadataRegistry.RegisterMessageTypeWithHierarchy(typeof(Start), [typeof(IMessage)]);
                messageMetadataRegistry.RegisterMessageTypeWithHierarchy(typeof(Due), [typeof(IMessage)]);
            }
            configuration.UseTransport(new LearningTransport { StorageDirectory = Path.Combine(directory, "transport"), TransportTransactionMode = TransportTransactionMode.ReceiveOnly });
            configuration.UsePersistence<OutboxPersistence>();
            configuration.EnableOutbox();
            configuration.ReportSagaTimeoutsToServiceControl("timeouts-queue");
            configuration.RegisterComponents(services => services.AddSingleton<ISagaTimeoutRouting>(new RecordingRouting()));
            configuration.EnableFeature<CaptureDispatcher>();
            configuration.EnableInstallers();

            var endpoint = await Endpoint.Start(configuration);
            try
            {
                await endpoint.SendLocal(new Start { Key = "key" });

                var timeoutsQueue = Path.Combine(directory, "transport", "timeouts-queue");
                var requested = await WaitForEvent(timeoutsQueue, "TimeoutRequested", 1);

                await SendCommand("control-1", "op-1", requested, expectedVersion: 1);
                _ = await WaitForEvent(timeoutsQueue, "TimeoutRescheduled", 1);

                // the same message again: the outbox deduplicates it
                await SendCommand("control-1", "op-1", requested, expectedVersion: 1);
                // a new message with the stale version: rejected
                await SendCommand("control-2", "op-2", requested, expectedVersion: 1);
                var rejected = await WaitForEvent(timeoutsQueue, "TimeoutChangeRejected", 1);
                await SendCommand("control-3", "op-3", requested, expectedVersion: 2, CancelTimeout);
                var canceled = await WaitForEvent(timeoutsQueue, "TimeoutCanceled", 1);

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(rejected["reason"]!.GetValue<string>(), Is.EqualTo("versionMismatch"));
                    Assert.That(rejected["operationId"]!.GetValue<string>(), Is.EqualTo("op-2"));
                    Assert.That(canceled["operationId"]!.GetValue<string>(), Is.EqualTo("op-3"));
                    Assert.That(ReadEvents(timeoutsQueue, "TimeoutRescheduled"), Has.Count.EqualTo(1), "The redelivered command has no second effect");
                    Assert.That(ReadEvents(timeoutsQueue, "TimeoutChangeRejected"), Has.Count.EqualTo(1));
                    Assert.That(Log.Where(l => l.StartsWith("outbox.get:control-1")), Is.All.EndsWith("routingApplied=True"), "The routing is applied before the outbox is read for a control command");
                    Assert.That(Log.Any(l => l.StartsWith("outbox.get:control-1")), Is.True);
                    Assert.That(Log.Where(l => l.StartsWith("outbox.begin:control-")), Is.All.EndsWith("routingApplied=True"));
                }
            }
            finally
            {
                await endpoint.Stop();
            }
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    const string RescheduleTimeout = "NServiceBus.SagaTimeouts.RescheduleTimeout";
    const string CancelTimeout = "NServiceBus.SagaTimeouts.CancelTimeout";

    static async Task SendCommand(string messageId, string operationId, JsonObject requested, long expectedVersion, string command = RescheduleTimeout, CancellationToken cancellationToken = default)
    {
        var body = new JsonObject
        {
            ["operationId"] = operationId,
            ["sagaType"] = requested["sagaType"]!.GetValue<string>(),
            ["sagaId"] = requested["sagaId"]!.GetValue<string>(),
            ["timeoutId"] = requested["timeoutId"]!.GetValue<string>(),
            ["expectedVersion"] = expectedVersion
        };
        if (command == RescheduleTimeout)
        {
            body["dueUtc"] = DateTimeOffset.UtcNow.AddHours(2);
        }
        var headers = new Dictionary<string, string>
        {
            [Headers.MessageId] = messageId,
            [Headers.EnclosedMessageTypes] = command,
            [Headers.ContentType] = "application/vnd.particular.control+json",
            ["NServiceBus.SagaTimeouts.Protocol"] = "saga-timeouts/1.0",
            ["NServiceBus.InfrastructureMessage"] = "true",
            ["NServiceBus.SagaTimeouts.Routing"] = "tenant-a"
        };
        var message = new OutgoingMessage(messageId, headers, Encoding.UTF8.GetBytes(body.ToJsonString()));
        await CaptureDispatcher.Dispatcher!.Dispatch(new TransportOperations(new TransportOperation(message, new UnicastAddressTag(requested["controlQueue"]!.GetValue<string>()))), new TransportTransaction(), cancellationToken);
    }

    static async Task<JsonObject> WaitForEvent(string queueDirectory, string type, int count, CancellationToken cancellationToken = default)
    {
        for (var i = 0; i < 200; i++)
        {
            var events = ReadEvents(queueDirectory, type);
            if (events.Count >= count)
            {
                return events[0];
            }

            await Task.Delay(50, cancellationToken);
        }

        throw new TimeoutException($"No {type} event arrived");
    }

    static List<JsonObject> ReadEvents(string queueDirectory, string type)
    {
        var events = new List<JsonObject>();
        if (!Directory.Exists(queueDirectory))
        {
            return events;
        }

        foreach (var file in Directory.EnumerateFiles(queueDirectory, "*", SearchOption.AllDirectories))
        {
            string content;
            try
            {
                content = File.ReadAllText(file);
            }
            catch (IOException)
            {
                continue;
            }

            // the learning transport keeps headers and body in separate files, so the event is recognized by its fields
            var start = content.IndexOf("{\"", StringComparison.Ordinal);
            if (start < 0 || !content.Contains("endpointName"))
            {
                continue;
            }

            var body = JsonNode.Parse(content[start..])!.AsObject();
            var matches = type switch
            {
                "TimeoutRequested" => body.ContainsKey("correlationValue"),
                "TimeoutRescheduled" => body.ContainsKey("timeoutType") && !body.ContainsKey("correlationValue"),
                "TimeoutChangeRejected" => body.ContainsKey("reason"),
                "TimeoutCanceled" => body.ContainsKey("controlQueue") && !body.ContainsKey("timeoutType") && !body.ContainsKey("reason"),
                _ => false
            };
            if (matches)
            {
                events.Add(body);
            }
        }

        return events;
    }

    static readonly ConcurrentQueue<string> LogQueue = new();
    static IEnumerable<string> Log => LogQueue.ToArray();

    sealed class RecordingRouting : ISagaTimeoutRouting
    {
        public string? GetRouting(ContextBag context) => "tenant-a";

        public void ApplyRouting(string routing, ContextBag context)
        {
            context.Set("test.routing", routing);
            LogQueue.Enqueue($"routing.apply:{routing}");
        }
    }

    sealed class CaptureDispatcher : Feature
    {
        public static IMessageDispatcher? Dispatcher { get; private set; }

        protected override void Setup(FeatureConfigurationContext context) => context.RegisterStartupTask(sp => new Capture(sp.GetRequiredService<IMessageDispatcher>()));

        sealed class Capture(IMessageDispatcher dispatcher) : FeatureStartupTask
        {
            protected override Task OnStart(IMessageSession session, CancellationToken cancellationToken = default)
            {
                Dispatcher = dispatcher;
                return Task.CompletedTask;
            }

            protected override Task OnStop(IMessageSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;
        }
    }

    sealed class OutboxPersistence : PersistenceDefinition, IPersistenceDefinitionFactory<OutboxPersistence>
    {
        OutboxPersistence()
        {
            Supports<StorageType.Sagas, NServiceBus.Features.LearningSagaPersistence>(new StorageType.SagasOptions { SupportsTimeoutManagement = true });
            Supports<StorageType.Outbox, RecordingOutboxFeature>();
        }

        static OutboxPersistence IPersistenceDefinitionFactory<OutboxPersistence>.Create() => new();
    }

    sealed class RecordingOutboxFeature : Feature
    {
        public RecordingOutboxFeature() => DependsOn<Outbox>();

        protected override void Setup(FeatureConfigurationContext context) => context.Services.AddSingleton<IOutboxStorage>(new RecordingOutboxStorage());
    }

    sealed class RecordingOutboxStorage : IOutboxStorage
    {
        public Task<OutboxMessage?> Get(string messageId, ContextBag context, CancellationToken cancellationToken = default)
        {
            LogQueue.Enqueue($"outbox.get:{messageId}:routingApplied={context.TryGet<string>("test.routing", out _)}");
            return Task.FromResult(messages.GetValueOrDefault(messageId));
        }

        public Task Store(OutboxMessage message, IOutboxTransaction transaction, ContextBag context, CancellationToken cancellationToken = default)
        {
            messages[message.MessageId] = message;
            return Task.CompletedTask;
        }

        public Task SetAsDispatched(string messageId, ContextBag context, CancellationToken cancellationToken = default)
        {
            messages[messageId] = new OutboxMessage(messageId, []);
            return Task.CompletedTask;
        }

        public Task<IOutboxTransaction> BeginTransaction(ContextBag context, CancellationToken cancellationToken = default)
        {
            LogQueue.Enqueue($"outbox.begin:{(context.TryGet<IncomingMessage>(out var incoming) ? incoming.MessageId : "?")}:routingApplied={context.TryGet<string>("test.routing", out _)}");
            return Task.FromResult<IOutboxTransaction>(new Transaction());
        }

        readonly ConcurrentDictionary<string, OutboxMessage> messages = new();

        sealed class Transaction : IOutboxTransaction
        {
            public Task Commit(CancellationToken cancellationToken = default) => Task.CompletedTask;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    sealed class OutboxSaga : Saga<OutboxSaga.State>, IAmStartedByMessages<Start>, IHandleTimeouts<Due>
    {
        public async Task Handle(Start message, IMessageHandlerContext context) => _ = await ScheduleTimeout(context, TimeSpan.FromHours(1), new Due());

        public Task Timeout(Due state, IMessageHandlerContext context) => Task.CompletedTask;

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<State> mapper) => mapper.MapSaga(s => s.Key).ToMessage<Start>(m => m.Key);

        public sealed class State : ContainSagaData
        {
            public string Key { get; set; } = "";
        }
    }

    public sealed class Start : IMessage
    {
        public string Key { get; set; } = "";
    }

    public sealed class Due : IMessage;
}
