namespace NServiceBus.AcceptanceTests.Core.Envelopes;

using System;
using System.Threading.Tasks;
using AcceptanceTesting;
using EndpointTemplates;
using Features;
using NUnit.Framework;

// A send fails instead of going out unwrapped, when its wrapper is not registered or throws.
public class When_wrapping_fails : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_fail_the_send_when_the_wrapper_is_not_registered()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<SenderWithoutWrapper>(b => b.When(async (session, ctx) =>
            {
                try
                {
                    await session.Send(new Message());
                }
                catch (Exception ex)
                {
                    ctx.Exception = ex;
                }

                ctx.MarkAsCompleted();
            }))
            .Run();

        Assert.That(context.Exception?.Message, Does.Contain("is not registered"));
    }

    [Test]
    public async Task Should_fail_the_send_when_the_wrapper_throws()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<SenderWithThrowingWrapper>(b => b.When(async (session, ctx) =>
            {
                try
                {
                    await session.Send(new Message());
                }
                catch (Exception ex)
                {
                    ctx.Exception = ex;
                }

                ctx.MarkAsCompleted();
            }))
            .Run();

        Assert.That(context.Exception?.Message, Is.EqualTo("The wrapper failed."));
    }

    public class Context : ScenarioContext
    {
        public Exception Exception { get; set; }
    }

    public class SenderWithoutWrapper : EndpointConfigurationBuilder
    {
        public SenderWithoutWrapper() =>
            EndpointSetup<DefaultServer>(c =>
            {
                c.OutgoingSerialization().WrapByDefault<JsonStructuredEnvelope.Wrapper>();
                c.ConfigureRouting().RouteToEndpoint(typeof(Message), "Receiver");
            });
    }

    public class SenderWithThrowingWrapper : EndpointConfigurationBuilder
    {
        public SenderWithThrowingWrapper() =>
            EndpointSetup<DefaultServer>(c =>
            {
                c.EnableFeature<ThrowingWrapperFeature>();
                c.OutgoingSerialization().WrapByDefault<ThrowingWrapper>();
                c.ConfigureRouting().RouteToEndpoint(typeof(Message), "Receiver");
            });
    }

    public class ThrowingWrapperFeature : Feature
    {
        protected override void Setup(FeatureConfigurationContext context) => context.AddEnvelopeWrapper<ThrowingWrapper>();
    }

    public class ThrowingWrapper : IEnvelopeWrapper
    {
        public WrappedEnvelope WrapEnvelope(Transport.TransportOperation operation, string options, Extensibility.ContextBag extensions) =>
            throw new InvalidOperationException("The wrapper failed.");
    }

    public class Message : IMessage;
}