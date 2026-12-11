namespace NServiceBus.AcceptanceTests.Core.Envelopes;

using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using MessageMutator;
using NUnit.Framework;

// An outgoing mutator runs before the wrap decision is made, so the decision follows the replacement type.
public class When_wrapping_sends_with_mutated_message_type : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_wrap_the_replacement_with_its_rule()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Sender>(b => b.When(session => session.Send(new OriginalMessage())))
            .WithEndpoint<Receiver>()
            .Run();

        Assert.That(context.Options, Is.EqualTo("replacement rule"));
    }

    public class Context : ScenarioContext
    {
        public string Options { get; set; }
    }

    public class Sender : EndpointConfigurationBuilder
    {
        public Sender() =>
            EndpointSetup<DefaultServer>(c =>
            {
                c.EnableFeature<JsonStructuredEnvelope.EnvelopeFeature>();
                c.OutgoingSerialization().WrapForMessageType<JsonStructuredEnvelope.Wrapper>(typeof(ReplacementMessage), "replacement rule");
                c.ConfigureRouting().RouteToEndpoint(typeof(OriginalMessage), typeof(Receiver));
                c.RegisterMessageMutator(new ReplaceMessageMutator());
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
        public Receiver() => EndpointSetup<DefaultServer>(c => c.EnableFeature<JsonStructuredEnvelope.EnvelopeFeature>());

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<ReplacementMessage>
        {
            public Task Handle(ReplacementMessage message, IMessageHandlerContext context)
            {
                testContext.Options = context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader];
                testContext.MarkAsCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class OriginalMessage : IMessage;

    public class ReplacementMessage : IMessage;
}