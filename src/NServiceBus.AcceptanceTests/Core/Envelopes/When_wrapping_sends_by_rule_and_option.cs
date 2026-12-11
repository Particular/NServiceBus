namespace NServiceBus.AcceptanceTests.Core.Envelopes;

using System.Collections.Concurrent;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NUnit.Framework;

// Precedence: a send option, then a destination rule, then a message type rule, then the endpoint default.
public class When_wrapping_sends_by_rule_and_option : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_choose_the_wrap_decision_for_each_send()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Sender>(b => b.When(async session =>
            {
                await session.Send(new DefaultMessage());
                await session.Send(new TypeRuledToOther());
                await session.Send(new TypeRuledToReceiver());
                await session.Send(new DestinationMessage());
                var sendOptions = new SendOptions();
                sendOptions.UseEnvelopeWrapper<JsonStructuredEnvelope.Wrapper>("option");
                await session.Send(new OptionMessage(), sendOptions);
            }))
            .WithEndpoint<Other>()
            .WithEndpoint<Receiver>()
            .Run();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.Options["Other/DefaultMessage"], Is.EqualTo("default"));
            Assert.That(context.Options["Other/TypeRuledToOther"], Is.EqualTo("message type"));
            Assert.That(context.Options["Receiver/DestinationMessage"], Is.EqualTo("destination"));
            Assert.That(context.Options["Receiver/TypeRuledToReceiver"], Is.EqualTo("destination"), "the destination rule overrides the message type rule");
            Assert.That(context.Options["Receiver/OptionMessage"], Is.EqualTo("option"), "the send option overrides the rules");
        }
    }

    public class Context : ScenarioContext
    {
        public ConcurrentDictionary<string, string> Options { get; } = new();

        public void Record(string key, string options)
        {
            Options[key] = options;
            if (Options.Count == 5)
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

                var wrapping = c.OutgoingSerialization();
                wrapping.WrapByDefault<JsonStructuredEnvelope.Wrapper>("default");
                wrapping.WrapForDestination<JsonStructuredEnvelope.Wrapper>(Conventions.EndpointNamingConvention(typeof(Receiver)), "destination");
                wrapping.WrapForMessageType<JsonStructuredEnvelope.Wrapper>(typeof(TypeRuled), "message type");

                var routing = c.ConfigureRouting();
                routing.RouteToEndpoint(typeof(DefaultMessage), typeof(Other));
                routing.RouteToEndpoint(typeof(TypeRuledToOther), typeof(Other));
                routing.RouteToEndpoint(typeof(TypeRuledToReceiver), typeof(Receiver));
                routing.RouteToEndpoint(typeof(DestinationMessage), typeof(Receiver));
                routing.RouteToEndpoint(typeof(OptionMessage), typeof(Receiver));
            });
    }

    public class Other : EndpointConfigurationBuilder
    {
        public Other() => EndpointSetup<DefaultServer>(c => c.EnableFeature<JsonStructuredEnvelope.EnvelopeFeature>());

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<DefaultMessage>, IHandleMessages<TypeRuledToOther>
        {
            public Task Handle(DefaultMessage message, IMessageHandlerContext context)
            {
                testContext.Record("Other/DefaultMessage", context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader]);
                return Task.CompletedTask;
            }

            public Task Handle(TypeRuledToOther message, IMessageHandlerContext context)
            {
                testContext.Record("Other/TypeRuledToOther", context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader]);
                return Task.CompletedTask;
            }
        }
    }

    public class Receiver : EndpointConfigurationBuilder
    {
        public Receiver() => EndpointSetup<DefaultServer>(c => c.EnableFeature<JsonStructuredEnvelope.EnvelopeFeature>());

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<DestinationMessage>, IHandleMessages<TypeRuledToReceiver>, IHandleMessages<OptionMessage>
        {
            public Task Handle(DestinationMessage message, IMessageHandlerContext context)
            {
                testContext.Record("Receiver/DestinationMessage", context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader]);
                return Task.CompletedTask;
            }

            public Task Handle(TypeRuledToReceiver message, IMessageHandlerContext context)
            {
                testContext.Record("Receiver/TypeRuledToReceiver", context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader]);
                return Task.CompletedTask;
            }

            public Task Handle(OptionMessage message, IMessageHandlerContext context)
            {
                testContext.Record("Receiver/OptionMessage", context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader]);
                return Task.CompletedTask;
            }
        }
    }

    public class DefaultMessage : IMessage;

    public class TypeRuled : IMessage;

    public class TypeRuledToOther : TypeRuled;

    public class TypeRuledToReceiver : TypeRuled;

    public class DestinationMessage : IMessage;

    public class OptionMessage : IMessage;
}