namespace NServiceBus.AcceptanceTests.Serialization;

using System;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NUnit.Framework;

public class When_replying_with_outgoing_serializers : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_reply_with_the_incoming_serializer_when_outgoing_serialization_is_configured()
    {
        var context = await Run<ReplierWithOutgoingSerializer>();

        Assert.That(context.ReplyContentType, Is.EqualTo(ContentTypes.Xml));
    }

    [Test]
    public async Task Should_reply_with_the_main_serializer_when_outgoing_serialization_is_not_configured()
    {
        var context = await Run<ReplierWithDeserializerOnly>();

        Assert.That(context.ReplyContentType, Is.EqualTo(ContentTypes.Json));
    }

    [Test]
    public async Task Should_let_the_reply_option_override_the_incoming_serializer()
    {
        var context = await Run<ReplierWithReplyOption>();

        Assert.That(context.ReplyContentType, Is.EqualTo(ContentTypes.Json));
    }

    static Task<Context> Run<TReplier>() where TReplier : EndpointConfigurationBuilder, new() =>
        Scenario.Define<Context>(c => c.Replier = typeof(TReplier))
            .WithEndpoint<Requester>(b => b.When((session, c) =>
            {
                var options = new SendOptions();
                options.SetDestination(Conventions.EndpointNamingConvention(c.Replier));
                options.UseSerializer(ContentTypes.Xml);
                return session.Send(new Request(), options);
            }))
            .WithEndpoint<TReplier>()
            .Run();

    public class Context : ScenarioContext
    {
        public Type Replier { get; set; }
        public string RequestContentType { get; set; }
        public string ReplyContentType { get; set; }
    }

    public class Requester : EndpointConfigurationBuilder
    {
        public Requester() => EndpointSetup<DefaultServer>(c => c.AddOutgoingSerializer<XmlSerializer>());

        [Handler]
        public class ReplyHandler(Context testContext) : IHandleMessages<Reply>
        {
            public Task Handle(Reply message, IMessageHandlerContext context)
            {
                testContext.ReplyContentType = context.MessageHeaders[Headers.ContentType];
                testContext.MarkAsCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class ReplierWithOutgoingSerializer : EndpointConfigurationBuilder
    {
        // The outgoing serializer has no rules; configuring it is enough to reply with the incoming serializer.
        public ReplierWithOutgoingSerializer() => EndpointSetup<DefaultServer>(c => c.AddOutgoingSerializer<XmlSerializer>());

        [Handler]
        public class Handler : IHandleMessages<Request>
        {
            public Task Handle(Request message, IMessageHandlerContext context) => context.Reply(new Reply());
        }
    }

    public class ReplierWithDeserializerOnly : EndpointConfigurationBuilder
    {
        public ReplierWithDeserializerOnly() => EndpointSetup<DefaultServer>(c => c.AddDeserializer<XmlSerializer>());

        [Handler]
        public class Handler : IHandleMessages<Request>
        {
            public Task Handle(Request message, IMessageHandlerContext context) => context.Reply(new Reply());
        }
    }

    public class ReplierWithReplyOption : EndpointConfigurationBuilder
    {
        public ReplierWithReplyOption() => EndpointSetup<DefaultServer>(c => c.AddOutgoingSerializer<XmlSerializer>());

        [Handler]
        public class Handler : IHandleMessages<Request>
        {
            public Task Handle(Request message, IMessageHandlerContext context)
            {
                var options = new ReplyOptions();
                options.UseSerializer(ContentTypes.Json);
                return context.Reply(new Reply(), options);
            }
        }
    }

    public class Request : ICommand;

    public class Reply : IMessage;
}