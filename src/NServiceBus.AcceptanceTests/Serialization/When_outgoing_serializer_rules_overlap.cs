namespace NServiceBus.AcceptanceTests.Serialization;

using System.Threading;
using System.Threading.Tasks;
using AcceptanceTesting;
using EndpointTemplates;
using Features;
using NUnit.Framework;
using Conventions = AcceptanceTesting.Customization.Conventions;

public class When_outgoing_serializer_rules_overlap : NServiceBusAcceptanceTest
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task Should_use_the_rule_for_the_most_derived_type(bool baseRuleFirst)
    {
        var context = await Scenario.Define<Context>(c => c.BaseRuleFirst = baseRuleFirst)
            .WithEndpoint<Publisher>(b => b.When(c => c.Subscribed, async session =>
            {
                await session.Publish(new OrderPlaced());
                await session.Publish(new OrderCancelled());
            }))
            .WithEndpoint<Subscriber>(b => b.When(async (session, ctx) =>
            {
                await session.Subscribe<OrderPlaced>();
                await session.Subscribe<OrderCancelled>();
                if (ctx.HasNativePubSubSupport)
                {
                    ctx.Subscribed = true;
                }
            }))
            .Run();

        using (Assert.EnterMultipleScope())
        {
            // The rule for OrderPlaced names the main serializer and wins over the rule for IEvent.
            Assert.That(context.OrderPlacedContentType, Is.EqualTo(ContentTypes.Json));
            Assert.That(context.OrderCancelledContentType, Is.EqualTo(ContentTypes.Xml));
        }
    }

    public class Context : ScenarioContext
    {
        public bool BaseRuleFirst { get; set; }
        public bool Subscribed { get; set; }
        public string OrderPlacedContentType { get; set; }
        public string OrderCancelledContentType { get; set; }

        public void OnSubscribed() => Subscribed = Interlocked.Increment(ref subscribedCount) >= 2;

        public void MaybeCompleted() => MarkAsCompleted(OrderPlacedContentType != null, OrderCancelledContentType != null);

        int subscribedCount;
    }

    public class Publisher : EndpointConfigurationBuilder
    {
        public Publisher() =>
            EndpointSetup<DefaultPublisher>((c, r) =>
            {
                var rules = c.OutgoingSerialization();
                if (((Context)r.ScenarioContext).BaseRuleFirst)
                {
                    rules.ForMessageType<IEvent>(ContentTypes.Xml);
                    rules.ForMessageType<OrderPlaced>(ContentTypes.Json);
                }
                else
                {
                    rules.ForMessageType<OrderPlaced>(ContentTypes.Json);
                    rules.ForMessageType<IEvent>(ContentTypes.Xml);
                }

                c.AddDeserializer<XmlSerializer>();

                c.OnEndpointSubscribed<Context>((s, context) =>
                {
                    if (s.SubscriberEndpoint.Contains(Conventions.EndpointNamingConvention(typeof(Subscriber))))
                    {
                        context.OnSubscribed();
                    }
                });
            }, metadata =>
            {
                metadata.RegisterSelfAsPublisherFor<OrderPlaced>(this);
                metadata.RegisterSelfAsPublisherFor<OrderCancelled>(this);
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
                    metadata.RegisterPublisherFor<OrderPlaced, Publisher>();
                    metadata.RegisterPublisherFor<OrderCancelled, Publisher>();
                });

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<OrderPlaced>, IHandleMessages<OrderCancelled>
        {
            public Task Handle(OrderPlaced message, IMessageHandlerContext context)
            {
                testContext.OrderPlacedContentType = context.MessageHeaders[Headers.ContentType];
                testContext.MaybeCompleted();
                return Task.CompletedTask;
            }

            public Task Handle(OrderCancelled message, IMessageHandlerContext context)
            {
                testContext.OrderCancelledContentType = context.MessageHeaders[Headers.ContentType];
                testContext.MaybeCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class OrderPlaced : IEvent;

    public class OrderCancelled : IEvent;
}