namespace NServiceBus.AcceptanceTests.Core.Envelopes;

using System.Collections.Concurrent;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NUnit.Framework;

// Operations are wrapped in both dispatch paths: immediate dispatch, and the batch that the handler's context dispatches at the end of the handler.
public class When_sending_wrapped_with_immediate_and_batched_dispatch : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_wrap_immediate_and_batched_operations()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Sender>(b => b.When(session => session.SendLocal(new Kickoff())))
            .WithEndpoint<Receiver>()
            .Run();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.Options["Immediate"], Is.EqualTo("default"));
            Assert.That(context.Options["Batched"], Is.EqualTo("default"));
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

    public class Sender : EndpointConfigurationBuilder
    {
        public Sender() =>
            EndpointSetup<DefaultServer>(c =>
            {
                c.EnableFeature<JsonStructuredEnvelope.EnvelopeFeature>();
                c.OutgoingSerialization().WrapByDefault<JsonStructuredEnvelope.Wrapper>("default");
                c.ConfigureRouting().RouteToEndpoint(typeof(Immediate), typeof(Receiver));
                c.ConfigureRouting().RouteToEndpoint(typeof(Batched), typeof(Receiver));
            });

        [Handler]
        public class Handler : IHandleMessages<Kickoff>
        {
            public async Task Handle(Kickoff message, IMessageHandlerContext context)
            {
                var immediate = new SendOptions();
                immediate.RequireImmediateDispatch();
                await context.Send(new Immediate(), immediate);
                await context.Send(new Batched());
            }
        }
    }

    public class Receiver : EndpointConfigurationBuilder
    {
        public Receiver() => EndpointSetup<DefaultServer>(c => c.EnableFeature<JsonStructuredEnvelope.EnvelopeFeature>());

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<Immediate>, IHandleMessages<Batched>
        {
            public Task Handle(Immediate message, IMessageHandlerContext context)
            {
                testContext.Record("Immediate", context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader]);
                return Task.CompletedTask;
            }

            public Task Handle(Batched message, IMessageHandlerContext context)
            {
                testContext.Record("Batched", context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader]);
                return Task.CompletedTask;
            }
        }
    }

    public class Kickoff : ICommand;

    public class Immediate : IMessage;

    public class Batched : IMessage;
}