namespace NServiceBus.AcceptanceTests.Core.Envelopes;

using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using Extensibility;
using Features;
using NServiceBus.Routing;
using NUnit.Framework;
using Transport;

public class When_recoverability_dispatches_a_native_message : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Delayed_retry_should_have_version_but_not_message_intent()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<RetryingEndpoint>()
            .Run();

        var attempts = context.TransportHeaders.ToArray();
        Assert.That(attempts, Has.Length.EqualTo(2));

        var (firstAttempt, delayedRetry) = (attempts[0], attempts[1]);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstAttempt, Does.Not.ContainKey(Headers.NServiceBusVersion));
            Assert.That(firstAttempt, Does.Not.ContainKey(Headers.MessageIntent));
            Assert.That(delayedRetry, Does.ContainKey(Headers.DelayedRetries));
            Assert.That(delayedRetry, Does.ContainKey(Headers.NServiceBusVersion), "Recoverability adds the version header when it is missing");
            Assert.That(delayedRetry, Does.Not.ContainKey(Headers.MessageIntent));
        }
    }

    [Test]
    public async Task Error_queue_copy_should_have_version_but_not_message_intent()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<FailingEndpoint>(b => b.DoNotFailOnErrorMessages())
            .WithEndpoint<ErrorSpy>()
            .Run();

        var errorQueueCopy = context.ErrorQueueTransportHeaders;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(errorQueueCopy, Does.ContainKey(Headers.NServiceBusVersion), "Recoverability adds the version header when it is missing");
            Assert.That(errorQueueCopy, Does.Not.ContainKey(Headers.MessageIntent));
        }
    }

    public class Context : ScenarioContext
    {
        public ConcurrentQueue<Dictionary<string, string>> TransportHeaders { get; } = new();
        public Dictionary<string, string> ErrorQueueTransportHeaders { get; set; }
        public int Attempts;
    }

    public class RetryingEndpoint : EndpointConfigurationBuilder
    {
        public RetryingEndpoint()
        {
            var template = new DefaultServer
            {
                TransportConfiguration = new ConfigureEndpointAcceptanceTestingTransport(false, true)
            };

            EndpointSetup(template, (c, _) =>
            {
                c.EnableFeature<RecordingEnvelopeFeature>();
                c.RegisterStartupTask<NativeMessageSender>();
                c.Recoverability().Delayed(d => d.NumberOfRetries(1).TimeIncrease(TimeSpan.FromMilliseconds(1)));
            });
        }

        [Handler]
        public class NativeMessageHandler(Context testContext) : IHandleMessages<NativeMessage>
        {
            public Task Handle(NativeMessage message, IMessageHandlerContext context)
            {
                if (Interlocked.Increment(ref testContext.Attempts) == 1)
                {
                    throw new SimulatedException();
                }

                testContext.MarkAsCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class FailingEndpoint : EndpointConfigurationBuilder
    {
        public FailingEndpoint() =>
            EndpointSetup<DefaultServer>(c =>
            {
                c.RegisterStartupTask<NativeMessageSender>();
                c.SendFailedMessagesTo(Conventions.EndpointNamingConvention(typeof(ErrorSpy)));
            });

        [Handler]
        public class NativeMessageHandler : IHandleMessages<NativeMessage>
        {
            public Task Handle(NativeMessage message, IMessageHandlerContext context) => throw new SimulatedException();
        }
    }

    public class ErrorSpy : EndpointConfigurationBuilder
    {
        public ErrorSpy() => EndpointSetup<DefaultServer>(c => c.EnableFeature<ErrorQueueRecordingEnvelopeFeature>());

        [Handler]
        public class NativeMessageHandler(Context testContext) : IHandleMessages<NativeMessage>
        {
            public Task Handle(NativeMessage message, IMessageHandlerContext context)
            {
                testContext.MarkAsCompleted();
                return Task.CompletedTask;
            }
        }
    }

    class NativeMessageSender(IMessageDispatcher dispatcher, ReceiveAddresses receiveAddresses) : FeatureStartupTask
    {
        protected override Task OnStart(IMessageSession session, CancellationToken cancellationToken = default)
        {
            var headers = new Dictionary<string, string>
            {
                [Headers.EnclosedMessageTypes] = typeof(NativeMessage).FullName
            };
            var message = new OutgoingMessage(Guid.NewGuid().ToString(), headers, Encoding.UTF8.GetBytes("{}"));
            var operation = new TransportOperation(message, new UnicastAddressTag(receiveAddresses.MainReceiveAddress));

            return dispatcher.Dispatch(new TransportOperations(operation), new TransportTransaction(), cancellationToken);
        }

        protected override Task OnStop(IMessageSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    class RecordingEnvelopeHandler(Context testContext) : IEnvelopeHandler
    {
        public Dictionary<string, string> UnwrapEnvelope(string nativeMessageId, IDictionary<string, string> incomingHeaders, ReadOnlySpan<byte> incomingBody, ContextBag extensions, IBufferWriter<byte> bodyWriter)
        {
            testContext.TransportHeaders.Enqueue(new Dictionary<string, string>(incomingHeaders));
            return null;
        }
    }

    class ErrorQueueRecordingEnvelopeHandler(Context testContext) : IEnvelopeHandler
    {
        public Dictionary<string, string> UnwrapEnvelope(string nativeMessageId, IDictionary<string, string> incomingHeaders, ReadOnlySpan<byte> incomingBody, ContextBag extensions, IBufferWriter<byte> bodyWriter)
        {
            testContext.ErrorQueueTransportHeaders = new Dictionary<string, string>(incomingHeaders);
            return null;
        }
    }

    class RecordingEnvelopeFeature : Feature
    {
        protected override void Setup(FeatureConfigurationContext context) => context.AddEnvelopeHandler<RecordingEnvelopeHandler>();
    }

    class ErrorQueueRecordingEnvelopeFeature : Feature
    {
        protected override void Setup(FeatureConfigurationContext context) => context.AddEnvelopeHandler<ErrorQueueRecordingEnvelopeHandler>();
    }

    public class NativeMessage : IMessage;
}