namespace NServiceBus.AcceptanceTests.Serialization;

using System.Collections.Concurrent;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NUnit.Framework;

public class When_overriding_outgoing_serializer : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_prefer_send_option_over_destination_over_message_type()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Sender>(b => b.When(async session =>
            {
                await session.Send(new PlainMessage { Case = "destination rule" });
                await session.Send(new TypedMessage { Case = "destination rule over message type rule" });

                var plainWithOption = new SendOptions();
                plainWithOption.UseSerializer(ContentTypes.Json);
                await session.Send(new PlainMessage { Case = "send option over destination rule" }, plainWithOption);

                var typedToOtherReceiver = new SendOptions();
                typedToOtherReceiver.SetDestination(Conventions.EndpointNamingConvention(typeof(ReceiverWithoutDestinationRule)));
                await session.Send(new TypedMessage { Case = "message type rule without destination rule" }, typedToOtherReceiver);
            }))
            .WithEndpoint<ReceiverWithDestinationRule>()
            .WithEndpoint<ReceiverWithoutDestinationRule>()
            .Run();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.ContentTypes["destination rule"], Is.EqualTo(ContentTypes.Xml));
            Assert.That(context.ContentTypes["destination rule over message type rule"], Is.EqualTo(ContentTypes.Xml));
            Assert.That(context.ContentTypes["send option over destination rule"], Is.EqualTo(ContentTypes.Json));
            Assert.That(context.ContentTypes["message type rule without destination rule"], Is.EqualTo(SecondJsonContentType));
        }
    }

    const string SecondJsonContentType = "application/vnd.typed+json";

    public class Context : ScenarioContext
    {
        public ConcurrentDictionary<string, string> ContentTypes { get; } = new();

        public void Record(string @case, string contentType)
        {
            ContentTypes[@case] = contentType;
            MarkAsCompleted(ContentTypes.Count == 4);
        }
    }

    public class Sender : EndpointConfigurationBuilder
    {
        public Sender() =>
            EndpointSetup<DefaultServer>(c =>
            {
                c.AddOutgoingSerializer<XmlSerializer>().ForDestination(Conventions.EndpointNamingConvention(typeof(ReceiverWithDestinationRule)));

                var typedJson = c.AddOutgoingSerializer<SystemJsonSerializer>();
                typedJson.ContentType(SecondJsonContentType);
                typedJson.ForMessageType<TypedMessage>();

                var routing = c.ConfigureRouting();
                routing.RouteToEndpoint(typeof(PlainMessage), typeof(ReceiverWithDestinationRule));
                routing.RouteToEndpoint(typeof(TypedMessage), typeof(ReceiverWithDestinationRule));
            });
    }

    public class ReceiverWithDestinationRule : EndpointConfigurationBuilder
    {
        public ReceiverWithDestinationRule() => EndpointSetup<DefaultServer>(c => c.AddDeserializer<XmlSerializer>());

        [Handler]
        public class PlainHandler(Context testContext) : IHandleMessages<PlainMessage>
        {
            public Task Handle(PlainMessage message, IMessageHandlerContext context)
            {
                testContext.Record(message.Case, context.MessageHeaders[Headers.ContentType]);
                return Task.CompletedTask;
            }
        }

        [Handler]
        public class TypedHandler(Context testContext) : IHandleMessages<TypedMessage>
        {
            public Task Handle(TypedMessage message, IMessageHandlerContext context)
            {
                testContext.Record(message.Case, context.MessageHeaders[Headers.ContentType]);
                return Task.CompletedTask;
            }
        }
    }

    public class ReceiverWithoutDestinationRule : EndpointConfigurationBuilder
    {
        public ReceiverWithoutDestinationRule() => EndpointSetup<DefaultServer>(c => c.AddDeserializer<SystemJsonSerializer>().ContentType(SecondJsonContentType));

        [Handler]
        public class TypedHandler(Context testContext) : IHandleMessages<TypedMessage>
        {
            public Task Handle(TypedMessage message, IMessageHandlerContext context)
            {
                testContext.Record(message.Case, context.MessageHeaders[Headers.ContentType]);
                return Task.CompletedTask;
            }
        }
    }

    public class PlainMessage : ICommand
    {
        public string Case { get; set; }
    }

    public class TypedMessage : ICommand
    {
        public string Case { get; set; }
    }
}