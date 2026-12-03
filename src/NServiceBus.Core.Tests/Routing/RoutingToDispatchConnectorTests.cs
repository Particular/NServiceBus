namespace NServiceBus.Core.Tests.Routing;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using NServiceBus.Pipeline;
using NServiceBus.Routing;
using NUnit.Framework;
using Testing;
using Transport;

[TestFixture]
public class RoutingToDispatchConnectorTests
{
    static RoutingToDispatchConnector NewHeaderPoolAwareConnector() => new(new HeaderPool(maxPoolSize: 8));

    [Test]
    public async Task Should_preserve_message_state_for_one_routing_strategy_for_allocation_reasons()
    {
        var behavior = NewHeaderPoolAwareConnector();
        IEnumerable<TransportOperation> operations = null;
        var testableRoutingContext = new TestableRoutingContext
        {
            RoutingStrategies =
            [
                new DestinationRoutingStrategy("destination1", "HeaderKeyAddedByTheRoutingStrategy1", "HeaderValueAddedByTheRoutingStrategy1")
            ]
        };
        var originalDispatchProperties = new DispatchProperties
        {
            { "SomeKey", "SomeValue" }
        };
        testableRoutingContext.Extensions.Set(originalDispatchProperties);
        var originalHeaders = new Dictionary<string, string> { { "SomeHeaderKey", "SomeHeaderValue" } };
        testableRoutingContext.Message = new OutgoingMessage("ID", originalHeaders, Array.Empty<byte>());
        await behavior.Invoke(testableRoutingContext, context =>
        {
            operations = context.Operations;
            return Task.CompletedTask;
        });

        Assert.That(operations.ToList(), Has.Count.EqualTo(1));

        TransportOperation destination1Operation = operations.ElementAt(0);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(destination1Operation.Message.MessageId, Is.EqualTo("ID"));
            Assert.That((destination1Operation.AddressTag as UnicastAddressTag)?.Destination, Is.EqualTo("destination1"));
        }
        Dictionary<string, string> destination1Headers = destination1Operation.Message.Headers;
        Assert.That(destination1Headers, Contains.Item(new KeyValuePair<string, string>("SomeHeaderKey", "SomeHeaderValue")));
        Assert.That(destination1Headers, Contains.Item(new KeyValuePair<string, string>("HeaderKeyAddedByTheRoutingStrategy1", "HeaderValueAddedByTheRoutingStrategy1")));
        Assert.That(destination1Headers, Is.SameAs(originalHeaders));
        DispatchProperties destination1DispatchProperties = destination1Operation.Properties;
        Assert.That(destination1DispatchProperties, Contains.Item(new KeyValuePair<string, string>("SomeKey", "SomeValue")));
        Assert.That(destination1DispatchProperties, Is.SameAs(originalDispatchProperties));
    }

    [Test]
    public async Task Should_copy_message_state_for_multiple_routing_strategies()
    {
        var behavior = NewHeaderPoolAwareConnector();
        List<TransportOperation> operations = null;
        var testableRoutingContext = new TestableRoutingContext
        {
            RoutingStrategies =
            [
                new DestinationRoutingStrategy("destination1", "HeaderKeyAddedByTheRoutingStrategy1", "HeaderValueAddedByTheRoutingStrategy1"),
                new DestinationRoutingStrategy("destination2", "HeaderKeyAddedByTheRoutingStrategy2", "HeaderValueAddedByTheRoutingStrategy2")
            ]
        };
        var originalDispatchProperties = new DispatchProperties
        {
            { "SomeKey", "SomeValue" }
        };
        testableRoutingContext.Extensions.Set(originalDispatchProperties);
        var originalHeaders = new Dictionary<string, string> { { "SomeHeaderKey", "SomeHeaderValue" } };
        testableRoutingContext.Message = new OutgoingMessage("ID", originalHeaders, Array.Empty<byte>());
        await behavior.Invoke(testableRoutingContext, context =>
        {
            operations = [.. context.Operations];
            return Task.CompletedTask;
        });

        Assert.That(operations, Has.Count.EqualTo(2));

        TransportOperation destination1Operation = operations.ElementAt(0);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(destination1Operation.Message.MessageId, Is.EqualTo("ID"));
            Assert.That((destination1Operation.AddressTag as UnicastAddressTag)?.Destination, Is.EqualTo("destination1"));
        }
        Dictionary<string, string> destination1Headers = destination1Operation.Message.Headers;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(destination1Headers, Contains.Item(new KeyValuePair<string, string>("SomeHeaderKey", "SomeHeaderValue")));
            Assert.That(destination1Headers, Contains.Item(new KeyValuePair<string, string>("HeaderKeyAddedByTheRoutingStrategy1", "HeaderValueAddedByTheRoutingStrategy1")));
            Assert.That(destination1Headers, Does.Not.Contain(new KeyValuePair<string, string>("HeaderKeyAddedByTheRoutingStrategy2", "HeaderValueAddedByTheRoutingStrategy2")));
            Assert.That(destination1Headers, Is.Not.SameAs(originalHeaders));
        }

        DispatchProperties destination1DispatchProperties = destination1Operation.Properties;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(destination1DispatchProperties, Contains.Item(new KeyValuePair<string, string>("SomeKey", "SomeValue")));
            Assert.That(destination1DispatchProperties, Is.Not.SameAs(originalDispatchProperties));
        }

        TransportOperation destination2Operation = operations.ElementAt(1);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(destination2Operation.Message.MessageId, Is.EqualTo("ID"));
            Assert.That((destination2Operation.AddressTag as UnicastAddressTag)?.Destination, Is.EqualTo("destination2"));
        }
        Dictionary<string, string> destination2Headers = destination2Operation.Message.Headers;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(destination2Headers, Contains.Item(new KeyValuePair<string, string>("SomeHeaderKey", "SomeHeaderValue")));
            Assert.That(destination2Headers, Contains.Item(new KeyValuePair<string, string>("HeaderKeyAddedByTheRoutingStrategy2", "HeaderValueAddedByTheRoutingStrategy2")));
            Assert.That(destination2Headers, Does.Not.Contain(new KeyValuePair<string, string>("HeaderKeyAddedByTheRoutingStrategy1", "HeaderValueAddedByTheRoutingStrategy1")));
            Assert.That(destination2Headers, Is.Not.SameAs(originalHeaders));
        }

        DispatchProperties destination2DispatchProperties = destination2Operation.Properties;
        Assert.That(destination2DispatchProperties, Is.Not.SameAs(originalDispatchProperties));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(destination2DispatchProperties, Contains.Item(new KeyValuePair<string, string>("SomeKey", "SomeValue")));

            Assert.That(destination1Headers, Is.Not.SameAs(destination2Headers));
            Assert.That(destination1DispatchProperties, Is.Not.SameAs(destination2DispatchProperties));
        }
    }

    [Test]
    public async Task Should_preserve_headers_generated_by_custom_routing_strategy()
    {
        var behavior = NewHeaderPoolAwareConnector();
        Dictionary<string, string> headers = null;
        await behavior.Invoke(new TestableRoutingContext { RoutingStrategies = [new HeaderModifyingRoutingStrategy()] }, context =>
            {
                headers = context.Operations.First().Message.Headers;
                return Task.CompletedTask;
            });

        Assert.That(headers.ContainsKey("CustomHeader"), Is.True);
    }

    [Test]
    public async Task Should_dispatch_immediately_if_user_requested()
    {
        var options = new SendOptions();
        options.RequireImmediateDispatch();

        var dispatched = false;
        var behavior = NewHeaderPoolAwareConnector();
        var message = new OutgoingMessage("ID", [], Array.Empty<byte>());

        await behavior.Invoke(new RoutingContext(message,
            new UnicastRoutingStrategy("Destination"), CreateContext(options, true)), c =>
            {
                dispatched = true;
                return Task.CompletedTask;
            });

        Assert.That(dispatched, Is.True);
    }

    [Test]
    public async Task Should_dispatch_immediately_if_not_sending_from_a_handler()
    {
        var dispatched = false;
        var behavior = NewHeaderPoolAwareConnector();
        var message = new OutgoingMessage("ID", [], Array.Empty<byte>());

        await behavior.Invoke(new RoutingContext(message,
            new UnicastRoutingStrategy("Destination"), CreateContext(new SendOptions(), false)), c =>
            {
                dispatched = true;
                return Task.CompletedTask;
            });

        Assert.That(dispatched, Is.True);
    }

    [Test]
    public async Task Should_not_dispatch_by_default()
    {
        var dispatched = false;
        var behavior = NewHeaderPoolAwareConnector();
        var message = new OutgoingMessage("ID", [], Array.Empty<byte>());

        await behavior.Invoke(new RoutingContext(message,
            new UnicastRoutingStrategy("Destination"), CreateContext(new SendOptions(), true)), c =>
            {
                dispatched = true;
                return Task.CompletedTask;
            });

        Assert.That(dispatched, Is.False);
    }

    [Test]
    public async Task Should_keep_original_headers_intact_for_multiple_routing_strategies_until_the_owner_drains()
    {
        var pool = new HeaderPool(maxPoolSize: 8);
        var behavior = new RoutingToDispatchConnector(pool);
        var owner = new FakeRootContext(pool);
        var originalHeaders = owner.RentHeaders();
        originalHeaders["SomeHeaderKey"] = "SomeHeaderValue";
        var routingContext = new RoutingContext(
            new OutgoingMessage("ID", originalHeaders, Array.Empty<byte>()),
            [new DestinationRoutingStrategy("destination1", "Key1", "Value1"), new DestinationRoutingStrategy("destination2", "Key2", "Value2")],
            owner);

        await behavior.Invoke(routingContext, _ => Task.CompletedTask);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(originalHeaders["SomeHeaderKey"], Is.EqualTo("SomeHeaderValue"), "The original headers must stay readable after the connector returns.");
            Assert.That(pool.Count, Is.Zero, "The original headers must not be pooled before the owner drains.");
        }

        owner.DrainHeaders();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(originalHeaders, Is.Empty, "The owner drain must clear the original headers.");
            // The stage here is a no-op and never dispatches, so the registered copies are not in use either.
            Assert.That(pool.Count, Is.EqualTo(3), "The original and the two undispatched copies are returned.");
        }
    }

    [Test]
    public async Task Should_keep_original_headers_readable_for_multiple_routing_strategies_when_dispatch_fails()
    {
        var pool = new HeaderPool(maxPoolSize: 8);
        var behavior = new RoutingToDispatchConnector(pool);
        var owner = new FakeRootContext(pool);
        var originalHeaders = owner.RentHeaders();
        originalHeaders["SomeHeaderKey"] = "SomeHeaderValue";
        var routingContext = new RoutingContext(
            new OutgoingMessage("ID", originalHeaders, Array.Empty<byte>()),
            [new DestinationRoutingStrategy("destination1", "Key1", "Value1"), new DestinationRoutingStrategy("destination2", "Key2", "Value2")],
            owner);
        Dictionary<string, string>[] copies = null;

        Assert.ThrowsAsync<InvalidOperationException>(() => behavior.Invoke(routingContext, context =>
        {
            copies = context.Operations.Select(o => o.Message.Headers).ToArray();
            // What ImmediateDispatchTerminator does when the dispatch fails.
            HeaderTracker.Find(context.Extensions)!.Abandon(context.Operations);
            throw new InvalidOperationException("dispatch failed");
        }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(originalHeaders["SomeHeaderKey"], Is.EqualTo("SomeHeaderValue"), "Behaviors unwinding from the failure can still read the original headers.");
            Assert.That(pool.Count, Is.Zero);
        }

        owner.DrainHeaders();

        using (Assert.EnterMultipleScope())
        {
            // The original was never handed to the transport, so the failed dispatch does not keep it alive.
            Assert.That(originalHeaders, Is.Empty);
            Assert.That(pool.Count, Is.EqualTo(1));
            Assert.That(copies, Has.All.ContainKey("SomeHeaderKey"), "Copies handed to the failed dispatch are left intact for the GC.");
        }
    }

    [Test]
    public async Task Should_not_return_original_headers_for_multiple_routing_strategies_when_there_is_no_owner()
    {
        var pool = new HeaderPool(maxPoolSize: 8);
        var behavior = new RoutingToDispatchConnector(pool);
        var originalHeaders = pool.Rent();
        originalHeaders["SomeHeaderKey"] = "SomeHeaderValue";
        var routingContext = new TestableRoutingContext
        {
            Message = new OutgoingMessage("ID", originalHeaders, Array.Empty<byte>()),
            RoutingStrategies =
            [
                new DestinationRoutingStrategy("destination1", "Key1", "Value1"),
                new DestinationRoutingStrategy("destination2", "Key2", "Value2")
            ]
        };

        await behavior.Invoke(routingContext, _ => Task.CompletedTask);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(originalHeaders["SomeHeaderKey"], Is.EqualTo("SomeHeaderValue"));
            Assert.That(pool.Count, Is.Zero);
        }
    }

    [Test]
    public async Task Should_promote_message_headers_to_pipeline_activity()
    {
        var behavior = NewHeaderPoolAwareConnector();
        var routingContext = new TestableRoutingContext();
        routingContext.Message.Headers[Headers.ContentType] = "test content type"; // one of the headers that will be mapped to tags

        using var pipelineActivity = new Activity("pipeline activity");
        routingContext.Extensions.SetOutgoingPipelineActivity(pipelineActivity);
        using var ambientActivity = new Activity("ambient activity");
        ambientActivity.Start();

        await behavior.Invoke(routingContext, _ => Task.CompletedTask);

        var contentTypeTag = pipelineActivity.GetTagItem(ActivityTags.ContentType);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(contentTypeTag, Is.EqualTo("test content type"), "should set tags on activity from pipeline context");

            Assert.That(ambientActivity.GetTagItem(ActivityTags.ContentType), Is.Null, "should not set tags on Activity.Current");
        }
    }

    static OutgoingSendContext CreateContext(SendOptions options, bool fromHandler)
    {
        var message = new MyMessage();
        var context = new OutgoingSendContext(new OutgoingLogicalMessage(message.GetType(), message), options.UserDefinedMessageId ?? Guid.NewGuid().ToString(), options.OutgoingHeaders, options.Context, new FakeRootContext());
        if (fromHandler)
        {
            context.Extensions.Set(new PendingTransportOperations());
        }
        return context;
    }

    class HeaderModifyingRoutingStrategy : RoutingStrategy
    {
        public override AddressTag Apply(Dictionary<string, string> headers)
        {
            headers["CustomHeader"] = "CustomValue";
            return new UnicastAddressTag("destination");
        }
    }

    class DestinationRoutingStrategy(string destination, string headerKey, string headerValue) : RoutingStrategy
    {
        public override AddressTag Apply(Dictionary<string, string> headers)
        {
            headers[headerKey] = headerValue;
            return new UnicastAddressTag(destination);
        }
    }

    class MyMessage : IMessage;

    [Test]
    public async Task Should_merge_receive_properties_when_declared_by_transport()
    {
        var behavior = NewHeaderPoolAwareConnector();

        var receiveProperties = new ReceiveProperties(new Dictionary<string, string>
        {
            ["MessageGroupId"] = "group-123",
            ["MessageDeduplicationId"] = "dedup-456"
        });

        TransportOperation transportOperation = null;

        var routingContext = new TestableRoutingContext
        {
            RoutingStrategies = [new UnicastRoutingStrategy("destination")]
        };
        routingContext.Extensions.Set(new IncomingMessage(routingContext.Message.MessageId, [], Array.Empty<byte>(), receiveProperties));

        await behavior.Invoke(routingContext, context =>
        {
            transportOperation = context.Operations.Single();
            return Task.CompletedTask;
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(transportOperation, Is.Not.Null);
            Assert.That(transportOperation!.Properties["MessageGroupId"], Is.EqualTo("group-123"));
            Assert.That(transportOperation!.Properties["MessageDeduplicationId"], Is.EqualTo("dedup-456"));
        }
    }

    [Test]
    public async Task Should_not_override_user_set_dispatch_property()
    {
        var behavior = NewHeaderPoolAwareConnector();

        var receiveProperties = new ReceiveProperties(new Dictionary<string, string>
        {
            ["MessageGroupId"] = "incoming-group"
        });

        var userDispatchProperties = new DispatchProperties
        {
            ["MessageGroupId"] = "user-specified-group"
        };

        TransportOperation transportOperation = null;

        var routingContext = new TestableRoutingContext
        {
            RoutingStrategies = [new UnicastRoutingStrategy("destination")]
        };
        routingContext.Extensions.Set(new IncomingMessage(routingContext.Message.MessageId, [], Array.Empty<byte>(), receiveProperties));
        routingContext.Extensions.Set(userDispatchProperties);

        await behavior.Invoke(routingContext, context =>
        {
            transportOperation = context.Operations.Single();
            return Task.CompletedTask;
        });

        Assert.That(transportOperation!.Properties["MessageGroupId"], Is.EqualTo("user-specified-group"),
            "User-set DispatchProperties should take precedence over ReceiveProperties");
    }

    [Test]
    public async Task Should_preserve_user_dispatch_properties_even_with_receive_properties()
    {
        var behavior = NewHeaderPoolAwareConnector();

        var receiveProperties = new ReceiveProperties(new Dictionary<string, string>
        {
            ["MessageGroupId"] = "incoming-group",
            ["DeduplicationId"] = "incoming-dedup"
        });

        var userDispatchProperties = new DispatchProperties
        {
            ["MessageGroupId"] = "user-group",
            ["Custom.Property"] = "custom-value"
        };

        TransportOperation transportOperation = null;

        var routingContext = new TestableRoutingContext
        {
            RoutingStrategies = [new UnicastRoutingStrategy("destination")]
        };
        routingContext.Extensions.Set(new IncomingMessage(routingContext.Message.MessageId, [], Array.Empty<byte>(), receiveProperties));
        routingContext.Extensions.Set(userDispatchProperties);

        await behavior.Invoke(routingContext, context =>
        {
            transportOperation = context.Operations.Single();
            return Task.CompletedTask;
        });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(transportOperation!.Properties["MessageGroupId"], Is.EqualTo("user-group"),
                "User-set property wins");
            Assert.That(transportOperation.Properties["DeduplicationId"], Is.EqualTo("incoming-dedup"),
                "Receive property merged when not set by user");
            Assert.That(transportOperation.Properties["Custom.Property"], Is.EqualTo("custom-value"),
                "User custom property preserved");
        }
    }
}