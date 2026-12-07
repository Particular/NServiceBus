namespace NServiceBus.AcceptanceTests.Core.Pipeline;

using System;
using System.Threading.Tasks;
using AcceptanceTesting;
using EndpointTemplates;
using NServiceBus.Pipeline;
using NUnit.Framework;

public class When_message_type_header_has_empty_entries : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_resolve_the_other_entries_and_invoke_the_handler()
    {
        var context = await Scenario.Define<Context>()
            .WithEndpoint<ReceivingEndpoint>(e => e
                .When(s => s.SendLocal(new MessageWithEmptyTypeHeaderEntries())))
            .Run();

        Assert.That(context.HandlerInvoked, Is.True);
    }

    public class Context : ScenarioContext
    {
        public bool HandlerInvoked { get; set; }
    }

    public class ReceivingEndpoint : EndpointConfigurationBuilder
    {
        public ReceivingEndpoint() =>
            EndpointSetup<DefaultServer>(c =>
            {
                c.Pipeline.Register<EmptyEntriesAddingBehavior>("Adds empty entries to the EnclosedMessageTypes header of incoming messages");
            });

        [Handler]
        public class MessageHandler(Context testContext) : IHandleMessages<MessageWithEmptyTypeHeaderEntries>
        {
            public Task Handle(MessageWithEmptyTypeHeaderEntries message, IMessageHandlerContext context)
            {
                testContext.HandlerInvoked = true;
                testContext.MarkAsCompleted();
                return Task.CompletedTask;
            }
        }

        class EmptyEntriesAddingBehavior : Behavior<IIncomingPhysicalMessageContext>
        {
            public override Task Invoke(IIncomingPhysicalMessageContext context, Func<Task> next)
            {
                context.Message.Headers[Headers.EnclosedMessageTypes] = $";{typeof(MessageWithEmptyTypeHeaderEntries).AssemblyQualifiedName};; ;{typeof(IMessageBase).AssemblyQualifiedName};";
                return next();
            }
        }
    }

    public interface IMessageBase : IMessage;

    public class MessageWithEmptyTypeHeaderEntries : IMessageBase;
}