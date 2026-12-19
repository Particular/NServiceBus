namespace NServiceBus.AcceptanceTests.Core.Envelopes;

using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NUnit.Framework;

// The responder unwraps the request but registers no wrapper, so its reply cannot be in the incoming format.
public class When_replying_without_envelope_wrapper : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_reply_without_envelope()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Requester>(b => b.When(session =>
            {
                var sendOptions = new SendOptions();
                sendOptions.UseEnvelopeWrapper<JsonStructuredEnvelope.Wrapper>("requester option");
                return session.Send(new Ask(), sendOptions);
            }))
            .WithEndpoint<Responder>()
            .Run();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.RequestOptions, Is.EqualTo("requester option"));
            Assert.That(context.ReplyWasWrapped, Is.False);
        }
    }

    public class Context : ScenarioContext
    {
        public string RequestOptions { get; set; }

        public bool ReplyWasWrapped { get; set; }
    }

    public class Requester : EndpointConfigurationBuilder
    {
        public Requester() =>
            EndpointSetup<DefaultServer>(c =>
            {
                c.EnableFeature<JsonStructuredEnvelope.EnvelopeFeature>();
                c.ConfigureRouting().RouteToEndpoint(typeof(Ask), typeof(Responder));
            });

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<Answer>
        {
            public Task Handle(Answer message, IMessageHandlerContext context)
            {
                testContext.ReplyWasWrapped = context.MessageHeaders.ContainsKey(JsonStructuredEnvelope.OptionsHeader);
                testContext.MarkAsCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class Responder : EndpointConfigurationBuilder
    {
        public Responder() => EndpointSetup<DefaultServer>(c => c.EnableFeature<JsonStructuredEnvelope.HandlerOnlyFeature>());

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<Ask>
        {
            public Task Handle(Ask message, IMessageHandlerContext context)
            {
                testContext.RequestOptions = context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader];
                return context.Reply(new Answer());
            }
        }
    }

    public class Ask : ICommand;

    public class Answer : IMessage;
}