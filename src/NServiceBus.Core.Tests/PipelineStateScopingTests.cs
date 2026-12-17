#nullable enable

namespace NServiceBus.Core.Tests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Extensibility;
using NServiceBus.Pipeline;
using NServiceBus.Routing;
using NUnit.Framework;
using Testing;
using Transport;

[TestFixture]
public class PipelineStateScopingTests
{
    [Test]
    public void Public_type_stays_retrievable_by_its_key_from_a_child_bag()
    {
        var root = new FakeRootContext();
        var child = new ContextBag(new ContextBag(root));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(child.TryGet("System.IServiceProvider", out IServiceProvider? byKey), Is.True);
            Assert.That(byKey, Is.SameAs(root.Builder));
            Assert.That(child.Get<IServiceProvider>(), Is.SameAs(root.Builder));
        }
    }

    [Test]
    public void Incoming_activity_stays_retrievable_by_its_key_from_a_child_bag()
    {
        var root = new FakeRootContext();
        using var activity = new Activity("incoming");

        root.SetIncomingPipelineActivity(activity);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(new ContextBag(root).TryGet("NServiceBus.Diagnostics.Activity.Incoming", out Activity? byKey), Is.True);
            Assert.That(byKey, Is.SameAs(activity));
        }
    }

    [Test]
    public void Nested_send_reads_its_own_operation_properties_and_the_outer_operation_keeps_its_own()
    {
        var outerProperties = new SendOptions().GetExtensions();
        var nestedProperties = new SendOptions().GetExtensions();

        var outerSend = new OutgoingSendContext(Message(), "outer", [], outerProperties, new FakeRootContext());
        var outerLogical = new OutgoingLogicalMessageContext("outer", [], Message(), [], outerSend);

        // A behavior of the outgoing logical stage sends another message.
        var nestedSend = new OutgoingSendContext(Message(), "nested", [], nestedProperties, outerLogical);
        var nestedLogical = new OutgoingLogicalMessageContext("nested", [], Message(), [], nestedSend);
        var nestedPhysical = new OutgoingPhysicalMessageContext(ReadOnlyMemory<byte>.Empty, [], nestedLogical);
        IRoutingContext nestedRouting = new RoutingContext(new OutgoingMessage("nested", [], ReadOnlyMemory<byte>.Empty), [], nestedPhysical);

        // The outer operation continues after the nested send returned.
        var outerPhysical = new OutgoingPhysicalMessageContext(ReadOnlyMemory<byte>.Empty, [], outerLogical);
        IRoutingContext outerRouting = new RoutingContext(new OutgoingMessage("outer", [], ReadOnlyMemory<byte>.Empty), [], outerPhysical);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(nestedSend.GetOperationProperties(), Is.SameAs(nestedProperties));
            Assert.That(nestedLogical.GetOperationProperties(), Is.SameAs(nestedProperties));
            Assert.That(nestedPhysical.GetOperationProperties(), Is.SameAs(nestedProperties));
            Assert.That(nestedRouting.GetOperationProperties(), Is.SameAs(nestedProperties));

            Assert.That(outerSend.GetOperationProperties(), Is.SameAs(outerProperties));
            Assert.That(outerLogical.GetOperationProperties(), Is.SameAs(outerProperties));
            Assert.That(outerPhysical.GetOperationProperties(), Is.SameAs(outerProperties));
            Assert.That(outerRouting.GetOperationProperties(), Is.SameAs(outerProperties));
        }
    }

    [Test]
    public void Outgoing_pipeline_started_without_an_operation_falls_back_to_its_own_bag()
    {
        var routing = new RoutingContext(new OutgoingMessage("id", [], ReadOnlyMemory<byte>.Empty), [], new FakeRootContext());

        Assert.That(((IRoutingContext)routing).GetOperationProperties(), Is.SameAs(routing.Extensions));
    }

    [Test]
    public void Operation_properties_of_a_context_that_is_not_the_class_of_core_are_its_extensions()
    {
        var context = new TestableOutgoingLogicalMessageContext();
        context.Extensions.Set("state", "value");

        var operationProperties = context.GetOperationProperties();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(operationProperties, Is.SameAs(context.Extensions));
            Assert.That(operationProperties.TryGet("state", out string? value), Is.True);
            Assert.That(value, Is.EqualTo("value"));
        }
    }

    [Test]
    public void Skip_serialization_does_not_leak_into_a_nested_send_that_reuses_the_message_id()
    {
        var outerSend = new OutgoingSendContext(Message(), "same-id", [], new ContextBag(), new FakeRootContext());
        var outerLogical = new OutgoingLogicalMessageContext("same-id", [], Message(), [], outerSend);

        outerLogical.SkipSerialization();

        var nestedSend = new OutgoingSendContext(Message(), "same-id", [], new ContextBag(), outerLogical);
        var nestedLogical = new OutgoingLogicalMessageContext("same-id", [], Message(), [], nestedSend);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(outerLogical.ShouldSkipSerialization(), Is.True);
            Assert.That(nestedLogical.ShouldSkipSerialization(), Is.False);
        }
    }

    [Test]
    public void Skip_serialization_of_a_nested_send_does_not_leak_to_the_outer_message()
    {
        var outerSend = new OutgoingSendContext(Message(), "outer", [], new ContextBag(), new FakeRootContext());
        var outerLogical = new OutgoingLogicalMessageContext("outer", [], Message(), [], outerSend);
        var nestedSend = new OutgoingSendContext(Message(), "nested", [], new ContextBag(), outerLogical);
        var nestedLogical = new OutgoingLogicalMessageContext("nested", [], Message(), [], nestedSend);

        nestedLogical.SkipSerialization();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(nestedLogical.ShouldSkipSerialization(), Is.True);
            Assert.That(outerLogical.ShouldSkipSerialization(), Is.False);
        }
    }

    [Test]
    public void Skip_serialization_works_on_a_context_that_is_not_the_class_of_core()
    {
        var context = new TestableOutgoingLogicalMessageContext();

        Assert.That(context.ShouldSkipSerialization(), Is.False);

        context.SkipSerialization();

        Assert.That(context.ShouldSkipSerialization(), Is.True);
    }

    static OutgoingLogicalMessage Message() => new(typeof(object), new object());
}
