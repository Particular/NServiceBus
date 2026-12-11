namespace NServiceBus.AcceptanceTests.Core.Envelopes;

using System.Collections.Concurrent;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NUnit.Framework;

// The responder has no wrap rule. Its replies use the format that the envelope handler recorded from the incoming message, unless a reply option overrides it.
public class When_replying_with_envelope_format_of_incoming_message : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_reply_in_the_incoming_format_unless_the_reply_option_overrides_it()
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
            Assert.That(context.Options["Answer"], Is.EqualTo("requester option"));
            Assert.That(context.Options["OverriddenAnswer"], Is.EqualTo("reply option"));
        }
    }

    public class Context : ScenarioContext
    {
        public ConcurrentDictionary<string, string> Options { get; } = new();

        public void Record(string key, string options)
        {
            Options[key] = options;
            if (Options.Count == 2)
            {
                MarkAsCompleted();
            }
        }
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
        public class Handler(Context testContext) : IHandleMessages<Answer>, IHandleMessages<OverriddenAnswer>
        {
            public Task Handle(Answer message, IMessageHandlerContext context)
            {
                testContext.Record("Answer", context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader]);
                return Task.CompletedTask;
            }

            public Task Handle(OverriddenAnswer message, IMessageHandlerContext context)
            {
                testContext.Record("OverriddenAnswer", context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader]);
                return Task.CompletedTask;
            }
        }
    }

    public class Responder : EndpointConfigurationBuilder
    {
        public Responder() => EndpointSetup<DefaultServer>(c => c.EnableFeature<JsonStructuredEnvelope.EnvelopeFeature>());

        [Handler]
        public class Handler : IHandleMessages<Ask>
        {
            public async Task Handle(Ask message, IMessageHandlerContext context)
            {
                await context.Reply(new Answer());

                var replyOptions = new ReplyOptions();
                replyOptions.UseEnvelopeWrapper<JsonStructuredEnvelope.Wrapper>("reply option");
                await context.Reply(new OverriddenAnswer(), replyOptions);
            }
        }
    }

    public class Ask : ICommand;

    public class Answer : IMessage;

    public class OverriddenAnswer : IMessage;
}