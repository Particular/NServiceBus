namespace NServiceBus.AcceptanceTests.Serialization;

using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AcceptanceTesting;
using EndpointTemplates;
using Features;
using NUnit.Framework;
using Conventions = AcceptanceTesting.Customization.Conventions;

// Runs with message-driven publish/subscribe in NServiceBus.AcceptanceTests and with native publish/subscribe in NServiceBus.Learning.AcceptanceTests.
public class When_publishing_with_outgoing_serializer : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_use_the_serializer_of_the_event_type_and_ignore_destination_rules()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Publisher>(b => b.When(c => c.Subscribed, async session =>
            {
                await session.Publish(new EventWithTypeRule());
                await session.Publish(new EventWithoutTypeRule());
            }))
            .WithEndpoint<Subscriber>(b => b.When(async (session, ctx) =>
            {
                await session.Subscribe<EventWithTypeRule>();
                await session.Subscribe<EventWithoutTypeRule>();
                if (ctx.HasNativePubSubSupport)
                {
                    ctx.Subscribed = true;
                }
            }))
            .Run();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.EventWithTypeRuleContentType, Is.EqualTo(ContentTypes.Xml));
            // The publisher has a destination rule for the subscriber, which publishes ignore.
            Assert.That(context.EventWithoutTypeRuleContentType, Is.EqualTo(ContentTypes.Json));

            // Only message-driven publishes have a unicast strategy per subscriber that a destination rule can match.
            var ignoredRuleWarnings = context.Logs.Count(l => l.Message.Contains("Destination rules apply only to sends"));
            Assert.That(ignoredRuleWarnings, Is.EqualTo(context.HasNativePubSubSupport ? 0 : 2));
        }
    }

    public class Context : ScenarioContext
    {
        public bool Subscribed { get; set; }
        public string EventWithTypeRuleContentType { get; set; }
        public string EventWithoutTypeRuleContentType { get; set; }

        public void OnSubscribed() => Subscribed = Interlocked.Increment(ref subscribedCount) >= 2;

        public void MaybeCompleted() => MarkAsCompleted(EventWithTypeRuleContentType != null, EventWithoutTypeRuleContentType != null);

        int subscribedCount;
    }

    public class Publisher : EndpointConfigurationBuilder
    {
        public Publisher() =>
            EndpointSetup<DefaultPublisher>(c =>
            {
                c.AddOutgoingSerializer<XmlSerializer>()
                    .ForMessageType<EventWithTypeRule>()
                    .ForDestination(Conventions.EndpointNamingConvention(typeof(Subscriber)));

                c.OnEndpointSubscribed<Context>((s, context) =>
                {
                    if (s.SubscriberEndpoint.Contains(Conventions.EndpointNamingConvention(typeof(Subscriber))))
                    {
                        context.OnSubscribed();
                    }
                });
            }, metadata =>
            {
                metadata.RegisterSelfAsPublisherFor<EventWithTypeRule>(this);
                metadata.RegisterSelfAsPublisherFor<EventWithoutTypeRule>(this);
            });
    }

    public class Subscriber : EndpointConfigurationBuilder
    {
        public Subscriber() =>
            EndpointSetup<DefaultServer>(c =>
                {
                    c.DisableFeature<AutoSubscribe>();
                    c.AddDeserializer<XmlSerializer>();
                },
                metadata =>
                {
                    metadata.RegisterPublisherFor<EventWithTypeRule, Publisher>();
                    metadata.RegisterPublisherFor<EventWithoutTypeRule, Publisher>();
                });

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<EventWithTypeRule>, IHandleMessages<EventWithoutTypeRule>
        {
            public Task Handle(EventWithTypeRule message, IMessageHandlerContext context)
            {
                testContext.EventWithTypeRuleContentType = context.MessageHeaders[Headers.ContentType];
                testContext.MaybeCompleted();
                return Task.CompletedTask;
            }

            public Task Handle(EventWithoutTypeRule message, IMessageHandlerContext context)
            {
                testContext.EventWithoutTypeRuleContentType = context.MessageHeaders[Headers.ContentType];
                testContext.MaybeCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class EventWithTypeRule : IEvent;

    public class EventWithoutTypeRule : IEvent;
}