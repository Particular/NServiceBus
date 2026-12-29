#nullable enable

namespace NServiceBus.Core.Tests.Reliability.Outbox;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using AcceptanceTests.Core.OpenTelemetry.Metrics;
using Microsoft.Extensions.Logging.Abstractions;
using NServiceBus.Outbox;
using NServiceBus.Pipeline;
using NServiceBus.Routing;
using NUnit.Framework;
using OpenTelemetry;
using Testing;
using Transport;
using Unicast.Messages;
using TransportOperation = Transport.TransportOperation;

[TestFixture]
[NonParallelizable]
public partial class TransportReceiveToPhysicalMessageConnectorTests
{
    [Test]
    public async Task Should_honor_stored_delivery_constraints()
    {
        var messageId = "id";
        var options = new DispatchProperties();
        var deliverTime = DateTimeOffset.UtcNow.AddDays(1);
        var maxTime = TimeSpan.FromDays(1);

        options["Destination"] = "test";

        options["DeliverAt"] = DateTimeOffsetHelper.ToWireFormattedString(deliverTime);
        options["DelayDeliveryFor"] = TimeSpan.FromSeconds(10).ToString();
        options["TimeToBeReceived"] = maxTime.ToString();

        fakeOutbox.ExistingMessage = new OutboxMessage(messageId, new[]
        {
            new NServiceBus.Outbox.TransportOperation("x", options, Array.Empty<byte>(), [])
        });

        var context = CreateContext(fakeBatchPipeline, messageId);

        await Invoke(context);

        var operationProperties = new DispatchProperties(fakeBatchPipeline.TransportOperations?.First().Properties);
        var delayDeliveryWith = operationProperties.DelayDeliveryWith;
        Assert.That(delayDeliveryWith, Is.Not.Null);
        Assert.That(delayDeliveryWith.Delay, Is.EqualTo(TimeSpan.FromSeconds(10)));

        var doNotDeliverBefore = operationProperties.DoNotDeliverBefore;
        Assert.That(doNotDeliverBefore, Is.Not.Null);
        Assert.That(doNotDeliverBefore.At.ToString(), Is.EqualTo(deliverTime.ToString()));

        var discard = operationProperties.DiscardIfNotReceivedBefore;
        Assert.That(discard, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(discard.MaxTime, Is.EqualTo(maxTime));

            Assert.That(fakeOutbox.StoredMessage, Is.Null);
        }
    }

    [Test]
    public async Task Should_honor_stored_direct_routing()
    {
        var messageId = "id";
        var properties = new DispatchProperties { ["Destination"] = "myEndpoint" };


        fakeOutbox.ExistingMessage = new OutboxMessage(messageId, new[]
        {
            new NServiceBus.Outbox.TransportOperation("x", properties, Array.Empty<byte>(), [])
        });

        var context = CreateContext(fakeBatchPipeline, messageId);

        await Invoke(context);

        var routing = fakeBatchPipeline.TransportOperations?.First().AddressTag as UnicastAddressTag;
        Assert.That(routing, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(routing.Destination, Is.EqualTo("myEndpoint"));
            Assert.That(fakeOutbox.StoredMessage, Is.Null);
        }
    }


    [TestCase(Registration.Hierarchy)]
    [TestCase(Registration.Bare)]
    [TestCase(Registration.None)]
    public async Task Should_honor_stored_pubsub_routing(Registration registration)
    {
        UseRegistry(registration);

        await Invoke(StoreEvent(typeof(MyEvent).AssemblyQualifiedName!));
        var routing = ReplayedRouting();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(routing.MessageType, Is.EqualTo(typeof(MyEvent)));
            Assert.That(fakeOutbox.StoredMessage, Is.Null);
        }
    }

    [Test]
    public async Task Should_resolve_stored_event_with_another_assembly_version_when_registered_with_hierarchy()
    {
        UseRegistry(Registration.Hierarchy, strict: true);

        await Invoke(StoreEvent($"{typeof(MyEvent).FullName}, {typeof(MyEvent).Assembly.GetName().Name}, Version=9.9.9.9, Culture=neutral, PublicKeyToken=null"));

        Assert.That(ReplayedRouting().MessageType, Is.EqualTo(typeof(MyEvent)));
    }

    [Test]
    public void Should_not_resolve_stored_event_by_full_name_from_another_assembly()
    {
        UseRegistry(Registration.Hierarchy, strict: true);

        Assert.ThrowsAsync<TypeLoadException>(() => Invoke(StoreEvent($"{typeof(MyEvent).FullName}, OtherAssembly, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null")));
    }

    [TestCase(Registration.Hierarchy, true)]
    [TestCase(Registration.None, false)]
    public async Task Should_only_resolve_hierarchy_registrations_in_strict_mode(Registration registration, bool resolves)
    {
        UseRegistry(registration, strict: true);

        if (resolves)
        {
            await Invoke(StoreEvent(typeof(MyEvent).AssemblyQualifiedName!));
            Assert.That(ReplayedRouting().MessageType, Is.EqualTo(typeof(MyEvent)));
        }
        else
        {
            Assert.ThrowsAsync<TypeLoadException>(() => Invoke(StoreEvent(typeof(MyEvent).AssemblyQualifiedName!)));
        }
    }

    [Test]
    public async Task Should_load_stored_event_by_name_when_distinct_registered_types_share_it()
    {
        UseRegistry(Registration.HierarchyOfCopyAndOriginal);

        await Invoke(StoreEvent(typeof(MyEvent).AssemblyQualifiedName!));

        Assert.That(ReplayedRouting().MessageType, Is.EqualTo(typeof(MyEvent)));
    }

    [Test]
    public void Should_not_resolve_stored_event_whose_name_distinct_registered_types_share_when_reflection_is_disabled()
    {
        UseRegistry(Registration.HierarchyOfCopyAndOriginal, strict: true);

        Assert.ThrowsAsync<TypeLoadException>(() => Invoke(StoreEvent(typeof(MyEvent).AssemblyQualifiedName!)));
    }

    TestableTransportReceiveContext StoreEvent(string eventType)
    {
        var messageId = "id";
        var properties = new DispatchProperties
        {
            ["EventType"] = eventType
        };

        fakeOutbox.ExistingMessage = new OutboxMessage(messageId,
        [
            new NServiceBus.Outbox.TransportOperation("x", properties, Array.Empty<byte>(), [])
        ]);

        return CreateContext(fakeBatchPipeline, messageId);
    }

    MulticastAddressTag ReplayedRouting()
    {
        var routing = fakeBatchPipeline.TransportOperations?.First().AddressTag as MulticastAddressTag;
        Assert.That(routing, Is.Not.Null);
        return routing!;
    }

    void UseRegistry(Registration registration, bool strict = false)
    {
        if (strict)
        {
            switchScope = ReflectionEnabledSwitch.Set(false);
        }

        registry = new MessageMetadataRegistry();
        if (registration == Registration.Hierarchy)
        {
            registry.RegisterMessageTypeWithHierarchy(typeof(MyEvent), []);
        }
        else if (registration == Registration.HierarchyOfCopyAndOriginal)
        {
            // The copy is registered first, so resolving to the original proves that replay loaded the type by name.
            registry.RegisterMessageTypeWithHierarchy(TypesInAnotherLoadContext.GetCopyOf(typeof(MyEvent)), []);
            registry.RegisterMessageTypeWithHierarchy(typeof(MyEvent), []);
        }
        else if (registration == Registration.Bare)
        {
            registry.RegisterMessageTypes([typeof(MyEvent)]);
        }
        registry.Initialize(_ => true, allowDynamicTypeLoading: !strict);

        behavior = new TransportReceiveToPhysicalMessageConnector(fakeOutbox, registry, new PipelineMetrics(fakeMeterFactory, "queue", "disc"), usageReportingMessageCounter, NullLogger<TransportReceiveToPhysicalMessageConnector>.Instance);
    }

    public enum Registration
    {
        Hierarchy,
        HierarchyOfCopyAndOriginal,
        Bare,
        None
    }

    // In v11 the snake_case name is the only one: delete Should_add_outbox_span_tag_when_deduplicating in
    // obsoletes-v10.cs and the attribute on this one.
    [Test]
    [OpenTelemetryV11Defaults]
    public async Task Should_add_snake_case_outbox_span_tag_when_deduplicating()
    {
        string messageId = Guid.NewGuid().ToString();
        fakeOutbox.ExistingMessage = new OutboxMessage(messageId, Array.Empty<NServiceBus.Outbox.TransportOperation>());
        var context = CreateContext(fakeBatchPipeline, messageId);

        using var pipelineActivity = new Activity("test activity");
        pipelineActivity.Start();
        context.Extensions.SetIncomingPipelineActivity(pipelineActivity);

        await Invoke(context);

        Assert.That(pipelineActivity.TagObjects.ToImmutableDictionary()["nservicebus.outbox.deduplicated_message"], Is.EqualTo(true));
    }

    [Test]
    public async Task Should_report_deduplicated_message_metric_when_deduplicating()
    {
        using var metricsListener = TestingMetricListener.SetupNServiceBusMetricsListener();

        string messageId = Guid.NewGuid().ToString();
        fakeOutbox.ExistingMessage = new OutboxMessage(messageId, Array.Empty<NServiceBus.Outbox.TransportOperation>());
        var context = CreateContext(fakeBatchPipeline, messageId);

        await Invoke(context);

        metricsListener.AssertMetric("nservicebus.outbox.duplicates", 1);
    }

    [Test]
    public async Task Should_not_add_batch_dispatch_events_when_no_batched_messages()
    {
        var context = CreateContext(fakeBatchPipeline, Guid.NewGuid().ToString());

        using var pipelineActivity = new Activity("test activity");
        pipelineActivity.Start();
        context.Extensions.SetIncomingPipelineActivity(pipelineActivity);

        await Invoke(context);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(pipelineActivity.Events.Count(e => e.Name == "Start dispatching"), Is.EqualTo(0));
            Assert.That(pipelineActivity.Events.Count(e => e.Name == "Finished dispatching"), Is.EqualTo(0));
        }
    }

    [Test]
    public async Task Should_store_outbox_message_when_outbox_is_enabled()
    {
        var context = CreateContext(fakeBatchPipeline, "id");

        await Invoke(context, c =>
        {
            c.Extensions.Get<PendingTransportOperations>().Add(
                new TransportOperation(new OutgoingMessage("out-1", [], Array.Empty<byte>()), new UnicastAddressTag("destination")));
            return Task.CompletedTask;
        });

        Assert.That(fakeOutbox.StoredMessage, Is.Not.Null);
        var stored = fakeOutbox.StoredMessage!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored.MessageId, Is.EqualTo("id"));
            Assert.That(stored.TransportOperations, Has.Length.EqualTo(1));
            Assert.That(stored.TransportOperations[0].Options!["Destination"], Is.EqualTo("destination"));
        }
    }

    [Test]
    public async Task Should_still_dispatch_when_outbox_is_disabled()
    {
        var noOpBehavior = new TransportReceiveToPhysicalMessageConnector(
            new NoOpOutboxStorage(), registry, new PipelineMetrics(fakeMeterFactory, "queue", "disc"), new UsageReportingMessageCounter(), NullLogger<TransportReceiveToPhysicalMessageConnector>.Instance);

        var context = CreateContext(fakeBatchPipeline, "id");

        await noOpBehavior.Invoke(context, c =>
        {
            c.Extensions.Get<PendingTransportOperations>().AddRange([
                new TransportOperation(new OutgoingMessage("out-1", [], Array.Empty<byte>()), new UnicastAddressTag("destination")),
                new TransportOperation(new OutgoingMessage("out-2", [], Array.Empty<byte>()), new MulticastAddressTag(typeof(MyEvent)))
            ]);
            return Task.CompletedTask;
        });

        Assert.That(fakeBatchPipeline.TransportOperations, Is.Not.Null);
        var dispatched = fakeBatchPipeline.TransportOperations!.ToArray();
        Assert.That(dispatched, Has.Length.EqualTo(2));

        var unicast = dispatched.Single(o => o.Message.MessageId == "out-1");
        var multicast = dispatched.Single(o => o.Message.MessageId == "out-2");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(((UnicastAddressTag)unicast.AddressTag).Destination, Is.EqualTo("destination"));
            Assert.That(((MulticastAddressTag)multicast.AddressTag).MessageType, Is.EqualTo(typeof(MyEvent)));

            // With no outbox there is nothing to round-trip the address tag through, so the operations are
            // dispatched without the routing strategy being serialized into their dispatch properties.
            Assert.That(unicast.Properties.ContainsKey("Destination"), Is.False);
            Assert.That(multicast.Properties.ContainsKey("EventType"), Is.False);
        }
    }

    [Test]
    public async Task Should_count_processed_message_for_usage_reporting()
    {
        await Invoke(CreateContext(fakeBatchPipeline, "id"));

        Assert.That(usageReportingMessageCounter.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task Should_not_count_duplicate_without_operations_for_usage_reporting()
    {
        fakeOutbox.ExistingMessage = new OutboxMessage("id", []);

        await Invoke(CreateContext(fakeBatchPipeline, "id"));

        Assert.That(usageReportingMessageCounter.Count, Is.Zero);
    }

    [Test]
    public async Task Should_count_duplicate_with_operations_for_usage_reporting()
    {
        var options = new DispatchProperties { ["Destination"] = "test" };
        fakeOutbox.ExistingMessage = new OutboxMessage("id", [new NServiceBus.Outbox.TransportOperation("x", options, Array.Empty<byte>(), [])]);

        await Invoke(CreateContext(fakeBatchPipeline, "id"));

        Assert.That(usageReportingMessageCounter.Count, Is.EqualTo(1));
    }

    [Test]
    public void Should_not_count_failed_message_for_usage_reporting()
    {
        Assert.ThrowsAsync<InvalidOperationException>(() => Invoke(CreateContext(fakeBatchPipeline, "id"), _ => throw new InvalidOperationException()));

        Assert.That(usageReportingMessageCounter.Count, Is.Zero);
    }

    [Test]
    public async Task Should_count_processed_message_for_usage_reporting_when_outbox_is_disabled()
    {
        var counter = new UsageReportingMessageCounter();
        var noOpBehavior = new TransportReceiveToPhysicalMessageConnector(
            new NoOpOutboxStorage(), registry, new PipelineMetrics(fakeMeterFactory, "queue", "disc"), counter, NullLogger<TransportReceiveToPhysicalMessageConnector>.Instance);

        await noOpBehavior.Invoke(CreateContext(fakeBatchPipeline, "id"), _ => Task.CompletedTask);

        Assert.That(counter.Count, Is.EqualTo(1));
    }

    static TestableTransportReceiveContext CreateContext(FakeBatchPipeline pipeline, string messageId)
    {
        var context = new TestableTransportReceiveContext
        {
            Message = new IncomingMessage(messageId, [], Array.Empty<byte>())
        };

        context.Extensions.Set<IPipelineCache>(new FakePipelineCache(pipeline));

        return context;
    }

    [SetUp]
    public void SetUp()
    {
        fakeOutbox = new FakeOutboxStorage();
        fakeBatchPipeline = new FakeBatchPipeline();
        fakeMeterFactory = new TestMeterFactory();

        usageReportingMessageCounter = new UsageReportingMessageCounter();

        UseRegistry(Registration.None);
    }

    [TearDown]
    public void TearDown()
    {
        switchScope?.Dispose();
        fakeMeterFactory.Dispose();
    }

    Task Invoke(ITransportReceiveContext context, Func<IIncomingPhysicalMessageContext, Task>? next = null) => behavior.Invoke(context, next ?? (_ => Task.CompletedTask));

    TransportReceiveToPhysicalMessageConnector behavior;
    IDisposable? switchScope;
    MessageMetadataRegistry registry;
    UsageReportingMessageCounter usageReportingMessageCounter;

    FakeBatchPipeline fakeBatchPipeline;
    FakeOutboxStorage fakeOutbox;
    TestMeterFactory fakeMeterFactory;

    class MyEvent;

    class FakePipelineCache(IPipeline<IBatchDispatchContext> pipeline) : IPipelineCache
    {
        public IPipeline<TContext> Pipeline<TContext>()
            where TContext : IBehaviorContext =>
            (IPipeline<TContext>)pipeline;
    }

    class FakeBatchPipeline : IPipeline<IBatchDispatchContext>
    {
        public IEnumerable<TransportOperation>? TransportOperations { get; set; }

        public Task Invoke(IBatchDispatchContext context)
        {
            TransportOperations = context.Operations;

            return Task.CompletedTask;
        }
    }
}