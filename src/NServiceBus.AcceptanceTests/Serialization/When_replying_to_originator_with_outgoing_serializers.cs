namespace NServiceBus.AcceptanceTests.Serialization;

using System;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NUnit.Framework;

// ReplyToOriginator runs while a later message is handled. The originator's serializer is not stored with the saga, so the reply uses the main serializer.
public class When_replying_to_originator_with_outgoing_serializers : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_reply_to_originator_with_the_main_serializer()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Requester>(b => b.When(session => session.Send(new StartOrder { OrderId = Guid.NewGuid() })))
            .WithEndpoint<SagaEndpoint>()
            .Run();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.StartContentType, Is.EqualTo(ContentTypes.Xml));
            Assert.That(context.ContinueContentType, Is.EqualTo(ContentTypes.Xml));
            Assert.That(context.OriginatorReplyContentType, Is.EqualTo(ContentTypes.Json));
        }
    }

    public class Context : ScenarioContext
    {
        public string StartContentType { get; set; }
        public string ContinueContentType { get; set; }
        public string OriginatorReplyContentType { get; set; }
    }

    public class Requester : EndpointConfigurationBuilder
    {
        public Requester() =>
            EndpointSetup<DefaultServer>(c =>
            {
                c.AddOutgoingSerializer<XmlSerializer>().ForMessageType<StartOrder>().ForMessageType<ContinueOrder>();
                c.ConfigureRouting().RouteToEndpoint(typeof(StartOrder), typeof(SagaEndpoint));
                c.ConfigureRouting().RouteToEndpoint(typeof(ContinueOrder), typeof(SagaEndpoint));
            });

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<OrderStarted>, IHandleMessages<OrderCompleted>
        {
            // The saga started; continue it with a message in XML, so the saga handles a message in another format than the one it started with.
            public Task Handle(OrderStarted message, IMessageHandlerContext context) => context.Send(new ContinueOrder { OrderId = message.OrderId });

            public Task Handle(OrderCompleted message, IMessageHandlerContext context)
            {
                testContext.OriginatorReplyContentType = context.MessageHeaders[Headers.ContentType];
                testContext.MarkAsCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class SagaEndpoint : EndpointConfigurationBuilder
    {
        public SagaEndpoint() => EndpointSetup<DefaultServer>(c => c.AddOutgoingSerializer<XmlSerializer>());

        [Saga]
        public class ReplyFormatSaga(Context testContext) : Saga<ReplyFormatSaga.ReplyFormatSagaData>, IAmStartedByMessages<StartOrder>, IHandleMessages<ContinueOrder>
        {
            public Task Handle(StartOrder message, IMessageHandlerContext context)
            {
                testContext.StartContentType = context.MessageHeaders[Headers.ContentType];
                return context.Reply(new OrderStarted { OrderId = message.OrderId });
            }

            public Task Handle(ContinueOrder message, IMessageHandlerContext context)
            {
                testContext.ContinueContentType = context.MessageHeaders[Headers.ContentType];
                MarkAsComplete();
                return ReplyToOriginator<OrderCompleted>(context, new OrderCompleted());
            }

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<ReplyFormatSagaData> mapper) =>
                mapper.MapSaga(s => s.OrderId)
                    .ToMessage<StartOrder>(m => m.OrderId)
                    .ToMessage<ContinueOrder>(m => m.OrderId);

            public class ReplyFormatSagaData : ContainSagaData
            {
                public virtual Guid OrderId { get; set; }
            }
        }
    }

    public class StartOrder : ICommand
    {
        public Guid OrderId { get; set; }
    }

    public class ContinueOrder : ICommand
    {
        public Guid OrderId { get; set; }
    }

    public class OrderStarted : IMessage
    {
        public Guid OrderId { get; set; }
    }

    public class OrderCompleted : IMessage;
}