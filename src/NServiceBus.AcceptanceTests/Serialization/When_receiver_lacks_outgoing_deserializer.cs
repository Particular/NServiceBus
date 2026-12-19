namespace NServiceBus.AcceptanceTests.Serialization;

using System;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NUnit.Framework;

// Shows current behavior; the sender does not check what the receiver can deserialize.
public class When_receiver_lacks_outgoing_deserializer : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_move_the_message_to_the_error_queue_without_retries()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Sender>(b => b.When(session => session.Send(new XmlMessage())))
            .WithEndpoint<JsonOnlyReceiver>(b => b.DoNotFailOnErrorMessages())
            .Run();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.HandlerInvoked, Is.False);
            Assert.That(context.FailedContentType, Is.EqualTo(ContentTypes.Xml));
            Assert.That(context.FailureException, Is.TypeOf<MessageDeserializationException>());
            Assert.That(context.FailureException.InnerException, Is.Not.Null);
            TestContext.Out.WriteLine(context.FailureException.ToString());
        }
    }

    public class Context : ScenarioContext
    {
        public bool HandlerInvoked { get; set; }
        public string FailedContentType { get; set; }
        public Exception FailureException { get; set; }
    }

    public class Sender : EndpointConfigurationBuilder
    {
        public Sender() =>
            EndpointSetup<DefaultServer>(c =>
            {
                c.AddOutgoingSerializer<XmlSerializer>().ForDestination(Conventions.EndpointNamingConvention(typeof(JsonOnlyReceiver)));
                c.ConfigureRouting().RouteToEndpoint(typeof(XmlMessage), typeof(JsonOnlyReceiver));
            });
    }

    public class JsonOnlyReceiver : EndpointConfigurationBuilder
    {
        public JsonOnlyReceiver() =>
            EndpointSetup<DefaultServer>((c, r) =>
            {
                c.Recoverability().Failed(f => f.OnMessageSentToErrorQueue((failed, _) =>
                {
                    var testContext = (Context)r.ScenarioContext;
                    testContext.FailedContentType = failed.Headers[Headers.ContentType];
                    testContext.FailureException = failed.Exception;
                    testContext.MarkAsCompleted();
                    return Task.CompletedTask;
                }));
            });

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<XmlMessage>
        {
            public Task Handle(XmlMessage message, IMessageHandlerContext context)
            {
                testContext.HandlerInvoked = true;
                return Task.CompletedTask;
            }
        }
    }

    public class XmlMessage : ICommand
    {
        public string Value { get; set; } = "value";
    }
}