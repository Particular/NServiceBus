#nullable enable

namespace NServiceBus.Core.Tests.Sagas.Timeouts;

using System.Linq;
using System.Threading.Tasks;
using NServiceBus.Unicast;
using NUnit.Framework;

[TestFixture]
public class InfrastructureHandlerRegistrationTests
{
    [Test]
    public void Infrastructure_handlers_should_not_be_listed_publicly()
    {
        var registry = new MessageHandlerRegistry();
        registry.AddInfrastructureHandler<Handler, Command>();

        Assert.That(registry.GetMessageTypes(), Is.Empty);
        Assert.That(registry.GetHandlersFor(typeof(Command)), Is.Empty);
    }

    [Test]
    public void Incoming_messages_should_only_reach_the_infrastructure_handler_for_a_control_message_type()
    {
        var registry = new MessageHandlerRegistry();
        registry.AddInfrastructureHandler<Handler, Command>();
        registry.AddMessageHandlerForMessage<CatchAll, object>();

        var handlers = registry.GetHandlersForIncomingMessage(typeof(Command));

        Assert.That(handlers, Has.Count.EqualTo(1));
        Assert.That(handlers.Single().IsInfrastructureHandler, Is.True);
        Assert.That(handlers.Single().HandlerType, Is.EqualTo(typeof(Handler)));
    }

    [Test]
    public void Other_messages_should_reach_user_handlers_as_before()
    {
        var registry = new MessageHandlerRegistry();
        registry.AddInfrastructureHandler<Handler, Command>();
        registry.AddMessageHandlerForMessage<CatchAll, object>();

        var handlers = registry.GetHandlersForIncomingMessage(typeof(string));

        Assert.That(handlers.Single().IsInfrastructureHandler, Is.False);
    }

    sealed class Command;

    sealed class Handler : IHandleMessages<Command>
    {
        public Task Handle(Command message, IMessageHandlerContext context) => Task.CompletedTask;
    }

    sealed class CatchAll : IHandleMessages<object>
    {
        public Task Handle(object message, IMessageHandlerContext context) => Task.CompletedTask;
    }
}
