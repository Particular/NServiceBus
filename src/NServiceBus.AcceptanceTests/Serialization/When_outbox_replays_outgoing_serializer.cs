namespace NServiceBus.AcceptanceTests.Serialization;

using System;
using System.Threading;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NServiceBus.Pipeline;
using NUnit.Framework;

public class When_outbox_replays_outgoing_serializer : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_dispatch_the_body_serialized_on_the_first_attempt()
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
            Assert.That(context.DownstreamContentType, Is.EqualTo(ContentTypes.Xml));
        }
    }

    public class Context : ScenarioContext
    {
        public int HandlerInvocations => handlerInvocations;
        public int DispatchAttempts => dispatchAttempts;
        public string DownstreamContentType { get; set; }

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
                c.AddOutgoingSerializer<XmlSerializer>();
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
                // A handler that ran again would choose JSON; the replay must carry the XML body from the first attempt.
                var options = new SendOptions();
                if (testContext.IncrementHandlerInvocations() == 1)
                {
                    options.UseSerializer<XmlSerializer>();
                }
                else
                {
                    options.UseSerializer<SystemJsonSerializer>();
                }

                return context.Send(new OrderPlaced(), options);
            }
        }
    }

    public class Downstream : EndpointConfigurationBuilder
    {
        public Downstream() => EndpointSetup<DefaultServer>(c => c.AddDeserializer<XmlSerializer>());

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<OrderPlaced>
        {
            public Task Handle(OrderPlaced message, IMessageHandlerContext context)
            {
                testContext.DownstreamContentType = context.MessageHeaders[Headers.ContentType];
                testContext.MarkAsCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class PlaceOrder : ICommand;

    public class OrderPlaced : ICommand;
}