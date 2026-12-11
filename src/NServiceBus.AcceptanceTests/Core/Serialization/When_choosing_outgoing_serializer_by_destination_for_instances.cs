namespace NServiceBus.AcceptanceTests.Core.Serialization;

using System.Collections.Concurrent;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NUnit.Framework;

// The destination rule names the logical endpoint; these routes resolve to instance-specific addresses or to the endpoint itself.
public class When_choosing_outgoing_serializer_by_destination_for_instances : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_match_the_logical_endpoint()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Sender>(b => b.When(async session =>
            {
                await session.Send(new MyMessage { Case = "distribution" });

                var specificInstance = new SendOptions();
                specificInstance.RouteToSpecificInstance("1");
                await session.Send(new MyMessage { Case = "specific instance" }, specificInstance);

                await session.SendLocal(new LocalMessage { Case = "this endpoint" });

                var explicitAddress = new SendOptions();
                explicitAddress.SetDestination(Conventions.EndpointNamingConvention(typeof(Receiver)) + "-1");
                await session.Send(new MyMessage { Case = "explicit instance address" }, explicitAddress);
            }))
            .WithEndpoint<Receiver>(b => b.CustomConfig(c => c.MakeInstanceUniquelyAddressable("1")))
            .Run();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.ContentTypes["distribution"], Is.EqualTo(ContentTypes.Xml));
            Assert.That(context.ContentTypes["specific instance"], Is.EqualTo(ContentTypes.Xml));
            Assert.That(context.ContentTypes["this endpoint"], Is.EqualTo(ContentTypes.Xml));
            // An explicit address has no logical endpoint, so the rule for the endpoint name does not match it.
            Assert.That(context.ContentTypes["explicit instance address"], Is.EqualTo(ContentTypes.Json));
        }
    }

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
                c.AddOutgoingSerializer<XmlSerializer>()
                    .ForDestination(Conventions.EndpointNamingConvention(typeof(Receiver)))
                    .ForDestination(Conventions.EndpointNamingConvention(typeof(Sender)));
                c.ConfigureRouting().RouteToEndpoint(typeof(MyMessage), typeof(Receiver));
            });

        [Handler]
        public class LocalHandler(Context testContext) : IHandleMessages<LocalMessage>
        {
            public Task Handle(LocalMessage message, IMessageHandlerContext context)
            {
                testContext.Record(message.Case, context.MessageHeaders[Headers.ContentType]);
                return Task.CompletedTask;
            }
        }
    }

    public class Receiver : EndpointConfigurationBuilder
    {
        public Receiver() => EndpointSetup<DefaultServer>(c => c.AddDeserializer<XmlSerializer>());

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<MyMessage>
        {
            public Task Handle(MyMessage message, IMessageHandlerContext context)
            {
                testContext.Record(message.Case, context.MessageHeaders[Headers.ContentType]);
                return Task.CompletedTask;
            }
        }
    }

    public class MyMessage : ICommand
    {
        public string Case { get; set; }
    }

    public class LocalMessage : ICommand
    {
        public string Case { get; set; }
    }
}