namespace NServiceBus.AcceptanceTests.Serialization;

using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NUnit.Framework;

public class When_choosing_outgoing_serializer_by_destination : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_serialize_each_send_for_its_destination()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Sender>(b => b.When(session => session.SendLocal(new Kickoff())))
            .WithEndpoint<JsonReceiver>()
            .WithEndpoint<XmlReceiver>()
            .Run();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.JsonReceiverContentType, Is.EqualTo(ContentTypes.Json));
            Assert.That(context.XmlReceiverContentType, Is.EqualTo(ContentTypes.Xml));
        }
    }

    public class Context : ScenarioContext
    {
        public string JsonReceiverContentType { get; set; }
        public string XmlReceiverContentType { get; set; }

        public void MaybeCompleted() => MarkAsCompleted(JsonReceiverContentType != null, XmlReceiverContentType != null);
    }

    public class Sender : EndpointConfigurationBuilder
    {
        public Sender() =>
            EndpointSetup<DefaultServer>(c =>
            {
                c.AddOutgoingSerializer<XmlSerializer>().ForDestination(Conventions.EndpointNamingConvention(typeof(XmlReceiver)));

                var routing = c.ConfigureRouting();
                routing.RouteToEndpoint(typeof(ToJsonReceiver), typeof(JsonReceiver));
                routing.RouteToEndpoint(typeof(ToXmlReceiver), typeof(XmlReceiver));
            });

        [Handler]
        public class KickoffHandler : IHandleMessages<Kickoff>
        {
            public async Task Handle(Kickoff message, IMessageHandlerContext context)
            {
                await context.Send(new ToJsonReceiver());
                await context.Send(new ToXmlReceiver());
            }
        }
    }

    public class JsonReceiver : EndpointConfigurationBuilder
    {
        public JsonReceiver() => EndpointSetup<DefaultServer>();

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<ToJsonReceiver>
        {
            public Task Handle(ToJsonReceiver message, IMessageHandlerContext context)
            {
                testContext.JsonReceiverContentType = context.MessageHeaders[Headers.ContentType];
                testContext.MaybeCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class XmlReceiver : EndpointConfigurationBuilder
    {
        public XmlReceiver() => EndpointSetup<DefaultServer>(c => c.AddDeserializer<XmlSerializer>());

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<ToXmlReceiver>
        {
            public Task Handle(ToXmlReceiver message, IMessageHandlerContext context)
            {
                testContext.XmlReceiverContentType = context.MessageHeaders[Headers.ContentType];
                testContext.MaybeCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class Kickoff : ICommand;

    public class ToJsonReceiver : ICommand;

    public class ToXmlReceiver : ICommand;
}