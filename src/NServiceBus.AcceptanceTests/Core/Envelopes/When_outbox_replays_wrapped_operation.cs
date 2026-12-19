namespace NServiceBus.AcceptanceTests.Core.Envelopes;

using System;
using System.Threading;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NServiceBus.Pipeline;
using NUnit.Framework;

// The outbox stores the wrapped operation, so the replay after a failed dispatch sends the envelope of the first attempt.
public class When_outbox_replays_wrapped_operation : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_dispatch_the_envelope_written_on_the_first_attempt()
    {
        Requires.OutboxPersistence();

        var context = await Scenario.Define<Context>()
            .WithEndpoint<OutboxEndpoint>(b => b.When(session => session.SendLocal(new PlaceOrder())))
            .WithEndpoint<Downstream>()
            .Run();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.HandlerInvocations, Is.EqualTo(1), "The retry must replay the stored operations without running the handler.");
            Assert.That(context.DispatchAttempts, Is.EqualTo(2));
            Assert.That(context.DownstreamOptions, Is.EqualTo("first attempt"));
        }
    }

    public class Context : ScenarioContext
    {
        public int HandlerInvocations => handlerInvocations;
        public int DispatchAttempts => dispatchAttempts;
        public string DownstreamOptions { get; set; }

        public int IncrementHandlerInvocations() => Interlocked.Increment(ref handlerInvocations);
        public int IncrementDispatchAttempts() => Interlocked.Increment(ref dispatchAttempts);

        int handlerInvocations;
        int dispatchAttempts;
    }

    public class OutboxEndpoint : EndpointConfigurationBuilder
    {
        public OutboxEndpoint() =>
            EndpointSetup<DefaultServer>((c, r) =>
            {
                c.LimitMessageProcessingConcurrencyTo(1);
                c.ConfigureTransport().TransportTransactionMode = TransportTransactionMode.ReceiveOnly;
                c.EnableOutbox();
                c.Recoverability().Immediate(i => i.NumberOfRetries(1));
                c.EnableFeature<JsonStructuredEnvelope.EnvelopeFeature>();
                c.OutgoingSerialization().WrapByDefault<JsonStructuredEnvelope.Wrapper>("second attempt");
                c.ConfigureRouting().RouteToEndpoint(typeof(OrderPlaced), typeof(Downstream));
                c.Pipeline.Register(new FailFirstDispatch((Context)r.ScenarioContext), "Fails the first dispatch after the outbox stored the operations");
            });

        class FailFirstDispatch(Context testContext) : IBehavior<IBatchDispatchContext, IBatchDispatchContext>
        {
            public Task Invoke(IBatchDispatchContext context, Func<IBatchDispatchContext, Task> next)
            {
                if (testContext.IncrementDispatchAttempts() == 1)
                {
                    throw new SimulatedException("Dispatch fails after the outbox stored the operations");
                }

                return next(context);
            }
        }

        [Handler]
        public class PlaceOrderHandler(Context testContext) : IHandleMessages<PlaceOrder>
        {
            public Task Handle(PlaceOrder message, IMessageHandlerContext context)
            {
                // A handler that ran again would choose the other option; the replay must carry the envelope from the first attempt.
                var options = new SendOptions();
                options.UseEnvelopeWrapper<JsonStructuredEnvelope.Wrapper>(testContext.IncrementHandlerInvocations() == 1 ? "first attempt" : "second attempt");
                return context.Send(new OrderPlaced(), options);
            }
        }
    }

    public class Downstream : EndpointConfigurationBuilder
    {
        public Downstream() => EndpointSetup<DefaultServer>(c => c.EnableFeature<JsonStructuredEnvelope.EnvelopeFeature>());

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<OrderPlaced>
        {
            public Task Handle(OrderPlaced message, IMessageHandlerContext context)
            {
                testContext.DownstreamOptions = context.MessageHeaders[JsonStructuredEnvelope.OptionsHeader];
                testContext.MarkAsCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class PlaceOrder : ICommand;

    public class OrderPlaced : ICommand;
}