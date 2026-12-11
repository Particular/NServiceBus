namespace NServiceBus.AcceptanceTests.Core.Serialization;

using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using Configuration.AdvancedExtensibility;
using NUnit.Framework;
using SubscriptionMigration;

public class When_publishing_with_outgoing_serializer_in_migration_mode : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_send_the_same_format_to_native_and_message_driven_subscribers()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<MessageDrivenSubscriber>()
            .WithEndpoint<NativeSubscriber>()
            .WithEndpoint<MigratedPublisher>(publisher => publisher
                .When(ctx => Task.FromResult(ctx.MessageDrivenSubscribed), (session, ctx) => session.Publish(new SomeEvent())))
            .Run();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.MessageDrivenContentType, Is.EqualTo(ContentTypes.Xml));
            Assert.That(context.NativeContentType, Is.EqualTo(ContentTypes.Xml));
        }
    }

    public class Context : ScenarioContext
    {
        public bool MessageDrivenSubscribed { get; set; }
        public string MessageDrivenContentType { get; set; }
        public string NativeContentType { get; set; }

        public void MaybeCompleted() => MarkAsCompleted(MessageDrivenContentType != null, NativeContentType != null);
    }

    public class MessageDrivenSubscriber : EndpointConfigurationBuilder
    {
        public MessageDrivenSubscriber() =>
            EndpointSetup<EndpointWithMessageDrivenPubSub>(c => c.AddDeserializer<XmlSerializer>(), p => p.RegisterPublisherFor<SomeEvent, MigratedPublisher>());

        [Handler]
        public class SomeHandler(Context testContext) : IHandleMessages<SomeEvent>
        {
            public Task Handle(SomeEvent message, IMessageHandlerContext context)
            {
                testContext.MessageDrivenContentType = context.MessageHeaders[Headers.ContentType];
                testContext.MaybeCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class NativeSubscriber : EndpointConfigurationBuilder
    {
        public NativeSubscriber() => EndpointSetup<EndpointWithNativePubSub>(c => c.AddDeserializer<XmlSerializer>());

        [Handler]
        public class SomeHandler(Context testContext) : IHandleMessages<SomeEvent>
        {
            public Task Handle(SomeEvent message, IMessageHandlerContext context)
            {
                testContext.NativeContentType = context.MessageHeaders[Headers.ContentType];
                testContext.MaybeCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class MigratedPublisher : EndpointConfigurationBuilder
    {
        public MigratedPublisher() =>
            EndpointSetup<EndpointWithNativePubSub>(c =>
            {
                c.GetSettings().Set("NServiceBus.Subscriptions.EnableMigrationMode", true);
                c.AddOutgoingSerializer<XmlSerializer>().ForMessageType<SomeEvent>();
                c.OnEndpointSubscribed<Context>((subscription, ctx) =>
                {
                    if (subscription.SubscriberEndpoint.Contains(Conventions.EndpointNamingConvention(typeof(MessageDrivenSubscriber))))
                    {
                        ctx.MessageDrivenSubscribed = true;
                    }
                });
            });
    }

    public class SomeEvent : IEvent;
}