namespace NServiceBus.AcceptanceTests.Serialization;

using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using MessageMutator;
using NUnit.Framework;

public class When_mutator_replaces_outgoing_message : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_use_the_rule_for_the_replacement_type()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Sender>(b => b.When(session => session.Send(new OriginalMessage())))
            .WithEndpoint<Receiver>()
            .Run();

        Assert.That(context.ReplacementContentType, Is.EqualTo(ContentTypes.Xml));
    }

    public class Context : ScenarioContext
    {
        public string ReplacementContentType { get; set; }
    }

    public class Sender : EndpointConfigurationBuilder
    {
        public Sender() =>
            EndpointSetup<DefaultServer>(c =>
            {
                c.AddOutgoingSerializer<XmlSerializer>().ForMessageType<ReplacementMessage>();
                c.RegisterMessageMutator(new ReplaceMessageMutator());
                c.ConfigureRouting().RouteToEndpoint(typeof(OriginalMessage), typeof(Receiver));
            });

        class ReplaceMessageMutator : IMutateOutgoingMessages
        {
            public Task MutateOutgoing(MutateOutgoingMessageContext context)
            {
                if (context.OutgoingMessage is OriginalMessage)
                {
                    context.UpdateMessage(new ReplacementMessage());
                }

                return Task.CompletedTask;
            }
        }
    }

    public class Receiver : EndpointConfigurationBuilder
    {
        public Receiver() => EndpointSetup<DefaultServer>(c => c.AddDeserializer<XmlSerializer>());

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<ReplacementMessage>
        {
            public Task Handle(ReplacementMessage message, IMessageHandlerContext context)
            {
                testContext.ReplacementContentType = context.MessageHeaders[Headers.ContentType];
                testContext.MarkAsCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class OriginalMessage : ICommand;

    public class ReplacementMessage : ICommand;
}