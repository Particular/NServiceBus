namespace NServiceBus.AcceptanceTests.Core.Envelopes;

using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using AcceptanceTesting;
using EndpointTemplates;
using NServiceBus.Features;
using NUnit.Framework;

// One publish produces one wrapped operation for all subscribers, so both subscribers receive the same envelope.
public class When_publishing_wrapped_event : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_deliver_the_same_envelope_to_every_subscriber()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Publisher>(b => b.When(c => c.SubscribedCount == 2, session => session.Publish(new OrderPlaced())))
            .WithEndpoint<Subscriber1>(b => b.When(session => session.Subscribe<OrderPlaced>()))
            .WithEndpoint<Subscriber2>(b => b.When(session => session.Subscribe<OrderPlaced>()))
            .Run();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.Options["Subscriber1"], Is.EqualTo("publish"));
            Assert.That(context.Options["Subscriber2"], Is.EqualTo("publish"));
        }
    }

    public class Context : ScenarioContext
    {
        public ConcurrentDictionary<string, string> Options { get; } = new();

        public int SubscribedCount => subscribedCount;

        public void OnSubscribed() => Interlocked.Increment(ref subscribedCount);

        public void Record(string subscriber, string options)
        {
            Options[subscriber] = options;
            if (Options.Count == 2)
            {
                MarkAsCompleted();
            }
        }

        int subscribedCount;
    }

    public class Publisher : EndpointConfigurationBuilder
    {
        public Publisher() =>
            EndpointSetup<DefaultPublisher>(c =>
            {
                c.EnableFeature<JsonStructuredEnvelope.EnvelopeFeature>();
                c.OutgoingSerialization().WrapByDefault<JsonStructuredEnvelope.Wrapper>("publish");
                c.OnEndpointSubscribed<Context>((_, context) => context.OnSubscribed());
            }, metadata => metadata.RegisterSelfAsPublisherFor<OrderPlaced>(this));
    }

    public class Subscriber1 : EndpointConfigurationBuilder
    {
        public Subscriber1() => EndpointSetup<DefaultServer>(c =>
            {
                c.EnableFeature<JsonStructuredEnvelope.EnvelopeFeature>();
                c.DisableFeature<AutoSubscribe>();
            }, metadata => metadata.RegisterPublisherFor<OrderPlaced, Publisher>());

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<OrderPlaced>
        {
            public Task Handle(OrderPlaced message, IMessageHandlerContext context)
            {
                testContext.Record("Subscriber1", context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader]);
                return Task.CompletedTask;
            }
        }
    }

    public class Subscriber2 : EndpointConfigurationBuilder
    {
        public Subscriber2() => EndpointSetup<DefaultServer>(c =>
            {
                c.EnableFeature<JsonStructuredEnvelope.EnvelopeFeature>();
                c.DisableFeature<AutoSubscribe>();
            }, metadata => metadata.RegisterPublisherFor<OrderPlaced, Publisher>());

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<OrderPlaced>
        {
            public Task Handle(OrderPlaced message, IMessageHandlerContext context)
            {
                testContext.Record("Subscriber2", context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader]);
                return Task.CompletedTask;
            }
        }
    }

    public class OrderPlaced : IEvent;
}