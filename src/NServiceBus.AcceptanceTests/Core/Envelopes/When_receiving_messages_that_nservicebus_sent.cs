namespace NServiceBus.AcceptanceTests.Core.Envelopes;

using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AcceptanceTesting;
using EndpointTemplates;
using Extensibility;
using Features;
using NUnit.Framework;

public class When_receiving_messages_that_nservicebus_sent : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Envelope_handlers_should_see_the_message_intent()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Endpoint>(b => b.When(c => c.EventSubscribed, session => session.SendLocal(new StartMessage())))
            .Run();

        var headers = context.TransportHeaders.ToArray();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(IntentsOf<StartMessage>(headers), Is.EqualTo("Send"));
            Assert.That(IntentsOf<ReplyMessage>(headers), Is.EqualTo("Reply"));
            Assert.That(IntentsOf<DelayedMessage>(headers), Is.EqualTo("Send"));
            Assert.That(IntentsOf<MyEvent>(headers), Is.EqualTo("Publish"));
            Assert.That(IntentsOf<RetriedMessage>(headers), Is.EqualTo("Send,Send"), "The delayed retry keeps the intent of the original message");
            Assert.That(Intents(headers.Where(h => h.ContainsKey(Headers.SubscriptionMessageType))), Is.EqualTo("Subscribe"));
        }
    }

    static string IntentsOf<TMessage>(IEnumerable<Dictionary<string, string>> headers) =>
        Intents(headers.Where(h => h.TryGetValue(Headers.EnclosedMessageTypes, out var types) && types.StartsWith(typeof(TMessage).FullName, StringComparison.Ordinal)));

    static string Intents(IEnumerable<Dictionary<string, string>> headers) =>
        string.Join(",", headers.Select(h => h.GetValueOrDefault(Headers.MessageIntent, "<missing>")));

    public class Context : ScenarioContext
    {
        public ConcurrentQueue<Dictionary<string, string>> TransportHeaders { get; } = new();
        public bool EventSubscribed { get; set; }
        public int RetriedMessageAttempts;
        int handledMessages;

        public void Handled()
        {
            if (Interlocked.Increment(ref handledMessages) == 5)
            {
                MarkAsCompleted();
            }
        }
    }

    public class Endpoint : EndpointConfigurationBuilder
    {
        public Endpoint()
        {
            var template = new DefaultServer
            {
                TransportConfiguration = new ConfigureEndpointAcceptanceTestingTransport(false, true)
            };

            EndpointSetup(template, (c, _) =>
            {
                c.EnableFeature<RecordingEnvelopeFeature>();
                c.Recoverability().Delayed(d => d.NumberOfRetries(1).TimeIncrease(TimeSpan.FromMilliseconds(1)));
                c.OnEndpointSubscribed<Context>((args, context) =>
                {
                    if (args.MessageType == typeof(MyEvent).AssemblyQualifiedName)
                    {
                        context.EventSubscribed = true;
                    }
                });
            }, metadata => metadata.RegisterPublisherFor<MyEvent, Endpoint>());
        }

        [Handler]
        public class StartMessageHandler(Context testContext) : IHandleMessages<StartMessage>
        {
            public async Task Handle(StartMessage message, IMessageHandlerContext context)
            {
                await context.Reply(new ReplyMessage());

                var delayed = new SendOptions();
                delayed.DelayDeliveryWith(TimeSpan.FromMilliseconds(1));
                delayed.RouteToThisEndpoint();
                await context.Send(new DelayedMessage(), delayed);

                await context.Publish(new MyEvent());
                await context.SendLocal(new RetriedMessage());

                testContext.Handled();
            }
        }

        [Handler]
        public class ReplyMessageHandler(Context testContext) : IHandleMessages<ReplyMessage>
        {
            public Task Handle(ReplyMessage message, IMessageHandlerContext context)
            {
                testContext.Handled();
                return Task.CompletedTask;
            }
        }

        [Handler]
        public class DelayedMessageHandler(Context testContext) : IHandleMessages<DelayedMessage>
        {
            public Task Handle(DelayedMessage message, IMessageHandlerContext context)
            {
                testContext.Handled();
                return Task.CompletedTask;
            }
        }

        [Handler]
        public class MyEventMessageHandler(Context testContext) : IHandleMessages<MyEvent>
        {
            public Task Handle(MyEvent message, IMessageHandlerContext context)
            {
                testContext.Handled();
                return Task.CompletedTask;
            }
        }

        [Handler]
        public class RetriedMessageHandler(Context testContext) : IHandleMessages<RetriedMessage>
        {
            public Task Handle(RetriedMessage message, IMessageHandlerContext context)
            {
                if (Interlocked.Increment(ref testContext.RetriedMessageAttempts) == 1)
                {
                    throw new SimulatedException();
                }

                testContext.Handled();
                return Task.CompletedTask;
            }
        }
    }

    class RecordingEnvelopeHandler(Context testContext) : IEnvelopeHandler
    {
        public Dictionary<string, string> UnwrapEnvelope(string nativeMessageId, IDictionary<string, string> incomingHeaders, ReadOnlySpan<byte> incomingBody, ContextBag extensions, IBufferWriter<byte> bodyWriter)
        {
            testContext.TransportHeaders.Enqueue(new Dictionary<string, string>(incomingHeaders));
            return null;
        }
    }

    class RecordingEnvelopeFeature : Feature
    {
        protected override void Setup(FeatureConfigurationContext context) => context.AddEnvelopeHandler<RecordingEnvelopeHandler>();
    }

    public class StartMessage : IMessage;

    public class ReplyMessage : IMessage;

    public class DelayedMessage : IMessage;

    public class RetriedMessage : IMessage;

    public class MyEvent : IEvent;
}