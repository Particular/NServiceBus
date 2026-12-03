namespace NServiceBus.Core.Tests;

using Pipeline;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Transport;

[TestFixture]
public class MessageSessionTests
{
    [Test]
    public async Task Should_not_share_root_context_across_operations()
    {
        var readValues = new List<int>();
        var messageOperations = new TestableMessageOperations
        {
            SendPipeline =
            {
                OnInvoke = context =>
                {
                    // read existing value
                    if (context.Extensions.TryGet<int>("test", out var i))
                    {
                        readValues.Add(i);
                    }

                    // set value on root
                    context.Extensions.SetOnRoot("test", 42);
                }
            }
        };

        var session = new MessageSession(loggingSlot: new EndpointLogSlot("Test", null), HeaderPool.AlwaysAllocate);
        session.Initialize(new ThrowingServiceProvider(), messageOperations, new ThrowingPipelineCache(), CancellationToken.None);

        await session.Send(new object());
        await session.Send(new object());
        await session.Send(new object());

        Assert.That(readValues, Is.Empty, "writes should not leak to other pipeline invocations");
    }

    [Test]
    public async Task Should_return_registered_headers_once_the_operation_completes()
    {
        var pool = new HeaderPool(maxPoolSize: 4);
        Dictionary<string, string> headers = null;
        string valueSeenWhileInOperation = null;
        var messageOperations = new TestableMessageOperations
        {
            SendPipeline =
            {
                OnInvoke = context =>
                {
                    headers = HeaderTracker.Rent(context.Extensions, pool, 0);
                    headers["key"] = "value";
                    valueSeenWhileInOperation = headers["key"];
                }
            }
        };

        var session = new MessageSession(loggingSlot: new EndpointLogSlot("Test", null), pool);
        session.Initialize(new ThrowingServiceProvider(), messageOperations, new ThrowingPipelineCache(), CancellationToken.None);

        await session.Send(new object());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(valueSeenWhileInOperation, Is.EqualTo("value"));
            Assert.That(headers, Is.Empty, "The session must return registered headers when the operation completes.");
            Assert.That(pool.Count, Is.EqualTo(2), "The test headers plus the outgoing headers MessageOperations rented for the operation itself.");
        }
    }

    [Test]
    public async Task Should_return_registered_headers_when_the_operation_throws()
    {
        var pool = new HeaderPool(maxPoolSize: 4);
        Dictionary<string, string> headers = null;
        var messageOperations = new TestableMessageOperations
        {
            SendPipeline =
            {
                OnInvoke = context =>
                {
                    // Emulates headers of a dispatch that completed before a later behavior failed.
                    headers = HeaderTracker.Rent(context.Extensions, pool, 0);
                    headers["key"] = "value";
                    throw new InvalidOperationException("behavior failed after dispatch");
                }
            }
        };

        var session = new MessageSession(loggingSlot: new EndpointLogSlot("Test", null), pool);
        session.Initialize(new ThrowingServiceProvider(), messageOperations, new ThrowingPipelineCache(), CancellationToken.None);

        Assert.ThrowsAsync<InvalidOperationException>(() => session.Send(new object()));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(headers, Is.Empty, "Headers of a dispatched message are returned even when the operation fails later.");
            Assert.That(pool.Count, Is.EqualTo(2), "The test headers plus the outgoing headers MessageOperations rented for the operation itself.");
        }
    }

    [Test]
    public void Should_propagate_endpoint_cancellation_status_to_context()
    {
        var messageOperations = new TestableMessageOperations
        {
            SendPipeline =
            {
                OnInvoke = context =>
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                }
            }
        };

        var session = new MessageSession(loggingSlot: new EndpointLogSlot("Test", null), HeaderPool.AlwaysAllocate);
        session.Initialize(new ThrowingServiceProvider(), messageOperations, new ThrowingPipelineCache(), new CancellationToken(true));

        Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await session.Send(new object(), CancellationToken.None));
    }

    [Test]
    public void Should_propagate_request_cancellation_status_to_context()
    {
        var messageOperations = new TestableMessageOperations
        {
            SendPipeline =
            {
                OnInvoke = context =>
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                }
            }
        };

        var session = new MessageSession(loggingSlot: new EndpointLogSlot("Test", null), HeaderPool.AlwaysAllocate);
        session.Initialize(new ThrowingServiceProvider(), messageOperations, new ThrowingPipelineCache(), CancellationToken.None);

        Assert.ThrowsAsync<OperationCanceledException>(async () => await session.Send(new object(), new CancellationToken(true)));
    }

    [Test]
    public async Task Deferred_session_should_wait_until_initialized()
    {
        var deferredSession = new MessageSession(loggingSlot: new EndpointLogSlot("Test", null), HeaderPool.AlwaysAllocate);
        var messageOperations = new TestableMessageOperations();

        var sendTask = deferredSession.Send(new object(), new SendOptions());

        await Task.Delay(50);
        Assert.That(sendTask.IsCompleted, Is.False);

        deferredSession.Initialize(new ThrowingServiceProvider(), messageOperations, new ThrowingPipelineCache(), CancellationToken.None);
        await sendTask;

        Assert.That(messageOperations.SendPipeline.LastContext, Is.Not.Null);
    }
}