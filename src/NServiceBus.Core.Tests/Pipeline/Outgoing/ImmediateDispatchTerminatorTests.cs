#nullable enable

namespace NServiceBus.Core.Tests.Pipeline.Outgoing;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using NServiceBus.Routing;
using NServiceBus.Testing;
using NServiceBus.Transport;

[TestFixture]
public class ImmediateDispatchTerminatorTests
{
    [Test]
    public async Task Should_keep_headers_intact_after_dispatch_until_the_owner_drains()
    {
        var pool = NewPool();
        var owner = new FakeRootContext(pool);
        var first = RentHeaders(owner, "message-1");
        var second = RentHeaders(owner, "message-2");

        var dispatcher = new FakeDispatcher();
        var terminator = new ImmediateDispatchTerminator(dispatcher);

        await terminator.Invoke(NewDispatchContext(owner, Operation(first), Operation(second)), _ => Task.CompletedTask);

        Assert.That(dispatcher.UnicastTransportOperations, Has.Count.EqualTo(2), "Dispatch must receive all operations.");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(first["NServiceBus.MessageId"], Is.EqualTo("message-1"), "Headers must stay readable after dispatch.");
            Assert.That(second["NServiceBus.MessageId"], Is.EqualTo("message-2"), "Headers must stay readable after dispatch.");
            Assert.That(pool.Count, Is.Zero, "Nothing may be pooled before the owner drains.");
        }

        owner.DrainHeaders();

        // ConcurrentStack is LIFO and the registration list is LIFO too: the drain pools the first dictionary last.
        var rentedFirst = pool.Rent();
        var rentedSecond = pool.Rent();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rentedFirst, Is.SameAs(first), "The first dictionary must be recycled.");
            Assert.That(rentedSecond, Is.SameAs(second), "The second dictionary must be recycled.");
            Assert.That(rentedFirst, Is.Empty, "Returned dictionaries must be cleared.");
            Assert.That(rentedSecond, Is.Empty, "Returned dictionaries must be cleared.");
        }
    }

    [Test]
    public async Task Should_not_return_headers_when_there_is_no_owner()
    {
        var pool = NewPool();
        var headers = RentHeaders(pool, "message-1");
        var terminator = new ImmediateDispatchTerminator(new FakeDispatcher());

        await terminator.Invoke(new TestableDispatchContext { Operations = [Operation(headers)] }, _ => Task.CompletedTask);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(headers["NServiceBus.MessageId"], Is.EqualTo("message-1"));
            Assert.That(pool.Count, Is.Zero);
        }
    }

    [Test]
    public async Task Should_not_return_header_dictionaries_to_the_pool_when_dispatch_fails()
    {
        var pool = NewPool();
        var owner = new FakeRootContext(pool);
        var headers = RentHeaders(owner, "message-1");

        var terminator = new ImmediateDispatchTerminator(new ThrowingDispatcher());

        Assert.ThrowsAsync<InvalidOperationException>(() => terminator.Invoke(NewDispatchContext(owner, Operation(headers)), _ => Task.CompletedTask));
        owner.DrainHeaders();

        var rentedAfterFailure = pool.Rent();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(headers["NServiceBus.MessageId"], Is.EqualTo("message-1"),
                "A dictionary whose dispatch failed must not be cleared.");
            Assert.That(rentedAfterFailure, Is.Not.SameAs(headers),
                "A dictionary whose dispatch failed must not be handed out again.");
            Assert.That(pool.Count, Is.Zero, "A dictionary whose dispatch failed must not be pooled.");
        }
    }

    [Test]
    public async Task Should_pool_only_dictionaries_owned_by_the_pool()
    {
        var pool = NewPool();
        var owner = new FakeRootContext(pool);
        var rented = RentHeaders(owner, "message-1");
        var foreign = new Dictionary<string, string> { ["NServiceBus.MessageId"] = "message-2" };

        var terminator = new ImmediateDispatchTerminator(new FakeDispatcher());

        await terminator.Invoke(NewDispatchContext(owner, Operation(rented), Operation(foreign)), _ => Task.CompletedTask);
        owner.DrainHeaders();

        var recycled = pool.Rent();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(recycled, Is.SameAs(rented), "Pool-owned dictionaries must be recycled.");
            Assert.That(pool.Count, Is.Zero, "Only the pool-owned dictionary may enter the pool.");
            Assert.That(foreign["NServiceBus.MessageId"], Is.EqualTo("message-2"),
                "Foreign dictionaries must not be cleared.");
        }
    }

    [Test]
    public async Task Should_return_headers_of_a_parked_operation_once_it_is_dispatched()
    {
        var pool = NewPool();
        var owner = new FakeRootContext(pool);
        var headers = RentHeaders(owner, "message-1");
        var operation = Operation(headers);
        // What RoutingToDispatchConnector does when it parks an operation in PendingTransportOperations.
        HeaderTracker.Find(owner.Extensions)!.Suspend([operation]);

        await new ImmediateDispatchTerminator(new FakeDispatcher()).Invoke(NewDispatchContext(owner, operation), _ => Task.CompletedTask);
        owner.DrainHeaders();

        Assert.That(pool.Rent(), Is.SameAs(headers), "A parked operation that is dispatched later is recycled by the owner.");
    }

    [Test]
    public void Should_keep_headers_of_a_parked_operation_that_is_never_dispatched_by_the_owner()
    {
        var pool = NewPool();
        var owner = new FakeRootContext(pool);
        var headers = RentHeaders(owner, "message-1");
        HeaderTracker.Find(owner.Extensions)!.Suspend([Operation(headers)]);

        owner.DrainHeaders();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(headers["NServiceBus.MessageId"], Is.EqualTo("message-1"), "A parked operation may be dispatched by someone else after the invocation ended.");
            Assert.That(pool.Count, Is.Zero);
        }
    }

    static HeaderPool NewPool() => new(maxPoolSize: 4);

    static Dictionary<string, string> RentHeaders(FakeRootContext owner, string messageId)
    {
        var headers = owner.RentHeaders();
        headers["NServiceBus.MessageId"] = messageId;
        return headers;
    }

    static Dictionary<string, string> RentHeaders(HeaderPool pool, string messageId)
    {
        var headers = pool.Rent();
        headers["NServiceBus.MessageId"] = messageId;
        return headers;
    }

    static DispatchContext NewDispatchContext(FakeRootContext owner, params TransportOperation[] operations) =>
        new(operations, owner);

    static TransportOperation Operation(Dictionary<string, string> headers) =>
        new(new OutgoingMessage(headers["NServiceBus.MessageId"], headers, Array.Empty<byte>()), new UnicastAddressTag("destination"));

    class FakeDispatcher : IMessageDispatcher
    {
        public List<UnicastTransportOperation> UnicastTransportOperations = [];

        public Task Dispatch(TransportOperations messages, TransportTransaction transportTransaction, CancellationToken cancellationToken = default)
        {
            UnicastTransportOperations = messages.UnicastTransportOperations;
            return Task.CompletedTask;
        }
    }

    class ThrowingDispatcher : IMessageDispatcher
    {
        public Task Dispatch(TransportOperations messages, TransportTransaction transportTransaction, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Dispatch failed");
    }
}
