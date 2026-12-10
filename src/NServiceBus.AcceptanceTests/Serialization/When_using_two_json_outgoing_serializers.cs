namespace NServiceBus.AcceptanceTests.Serialization;

using System.Text.Json;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NUnit.Framework;

public class When_using_two_json_outgoing_serializers : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_serialize_each_message_type_with_its_own_configuration()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Sender>(b => b.When(async session =>
            {
                await session.Send(new CamelCaseMessage { Value = "camel" });
                await session.Send(new IndentedMessage { Value = "indented" });
            }))
            .WithEndpoint<Receiver>()
            .Run();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.CamelCaseContentType, Is.EqualTo(CamelCaseJson));
            Assert.That(context.CamelCaseValue, Is.EqualTo("camel"));
            Assert.That(context.IndentedContentType, Is.EqualTo(IndentedJson));
            Assert.That(context.IndentedValue, Is.EqualTo("indented"));
        }
    }

    const string CamelCaseJson = "application/vnd.camel+json";
    const string IndentedJson = "application/vnd.indented+json";

    public class Context : ScenarioContext
    {
        public string CamelCaseContentType { get; set; }
        public string CamelCaseValue { get; set; }
        public string IndentedContentType { get; set; }
        public string IndentedValue { get; set; }

        public void MaybeCompleted() => MarkAsCompleted(CamelCaseValue != null, IndentedValue != null);
    }

    public class Sender : EndpointConfigurationBuilder
    {
        public Sender() =>
            EndpointSetup<DefaultServer>(c =>
            {
                var camelCase = c.AddOutgoingSerializer<SystemJsonSerializer>();
                camelCase.ContentType(CamelCaseJson);
                camelCase.Options(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                camelCase.ForMessageType<CamelCaseMessage>();

                var indented = c.AddOutgoingSerializer<SystemJsonSerializer>();
                indented.ContentType(IndentedJson);
                indented.Options(new JsonSerializerOptions { WriteIndented = true });
                indented.ForMessageType<IndentedMessage>();

                c.ConfigureRouting().RouteToEndpoint(typeof(CamelCaseMessage), typeof(Receiver));
                c.ConfigureRouting().RouteToEndpoint(typeof(IndentedMessage), typeof(Receiver));
            });
    }

    public class Receiver : EndpointConfigurationBuilder
    {
        public Receiver() =>
            EndpointSetup<DefaultServer>(c =>
            {
                var camelCase = c.AddDeserializer<SystemJsonSerializer>();
                camelCase.ContentType(CamelCaseJson);
                camelCase.Options(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

                c.AddDeserializer<SystemJsonSerializer>().ContentType(IndentedJson);
            });

        [Handler]
        public class Handler(Context testContext) : IHandleMessages<CamelCaseMessage>, IHandleMessages<IndentedMessage>
        {
            public Task Handle(CamelCaseMessage message, IMessageHandlerContext context)
            {
                testContext.CamelCaseContentType = context.MessageHeaders[Headers.ContentType];
                testContext.CamelCaseValue = message.Value;
                testContext.MaybeCompleted();
                return Task.CompletedTask;
            }

            public Task Handle(IndentedMessage message, IMessageHandlerContext context)
            {
                testContext.IndentedContentType = context.MessageHeaders[Headers.ContentType];
                testContext.IndentedValue = message.Value;
                testContext.MaybeCompleted();
                return Task.CompletedTask;
            }
        }
    }

    public class CamelCaseMessage : ICommand
    {
        public string Value { get; set; }
    }

    public class IndentedMessage : ICommand
    {
        public string Value { get; set; }
    }
}