namespace NServiceBus.Unicast.Tests;

using System;
using Core.Tests;
using NUnit.Framework;
using Unicast.Messages;

// Strict registered-only mode is the registry behavior when reflection-based features are disabled.
[TestFixture]
[NonParallelizable]
public class MessageMetadataRegistryStrictModeTests
{
    [SetUp]
    public void DisableReflection() => switchScope = ReflectionEnabledSwitch.Set(false);

    [TearDown]
    public void RestoreReflection() => switchScope.Dispose();

    [Test]
    public void Should_throw_actionable_exception_for_unregistered_message_type()
    {
        var registry = CreateStrictRegistry();

        var exception = Assert.Throws<Exception>(() => registry.GetMessageMetadata(typeof(MyOtherMessage)));

        AssertStrictModeExceptionGuidance(exception);
    }

    [Test]
    public void Should_resolve_registered_message_type_in_strict_mode()
    {
        var registry = CreateStrictRegistry();

        var metadata = registry.GetMessageMetadata(typeof(MyMessage));

        Assert.That(metadata.MessageType, Is.EqualTo(typeof(MyMessage)));
    }

    [Test]
    public void Should_register_generated_hierarchy_pre_registration_during_initialization_in_strict_mode()
    {
        var registry = new MessageMetadataRegistry();
        registry.RegisterMessageTypeWithHierarchy(typeof(MyMessage), [typeof(IMessage)]);
        registry.Initialize(new Conventions().IsMessageType, true);

        Assert.That(registry.GetMessageMetadata(typeof(MyMessage)).MessageType, Is.EqualTo(typeof(MyMessage)));
    }

    [Test]
    public void Should_fail_bare_pre_registration_during_initialization_in_strict_mode()
    {
        var registry = new MessageMetadataRegistry();
        registry.RegisterMessageTypes([typeof(MyMessage)]);

        var exception = Assert.Throws<Exception>(() => registry.Initialize(new Conventions().IsMessageType, true));

        AssertStrictModeExceptionGuidance(exception);
    }

    [Test]
    public void Should_fail_bare_registration_after_initialization_in_strict_mode()
    {
        var registry = CreateStrictRegistry();

        var exception = Assert.Throws<Exception>(() => registry.RegisterMessageTypes([typeof(MyOtherMessage)]));

        AssertStrictModeExceptionGuidance(exception);
    }

    [Test]
    public void Should_accept_bare_registration_of_a_type_registered_with_its_hierarchy_in_strict_mode()
    {
        var registry = new MessageMetadataRegistry();
        registry.RegisterMessageTypeWithHierarchy(typeof(MyMessage), [typeof(IMessage)]);
        registry.RegisterMessageTypes([typeof(MyMessage)]);
        registry.Initialize(new Conventions().IsMessageType, true);

        registry.RegisterMessageTypes([typeof(MyMessage)]);

        Assert.That(registry.GetMessageMetadata(typeof(MyMessage)).MessageType, Is.EqualTo(typeof(MyMessage)));
    }

    [Test]
    public void Should_return_null_for_unknown_identifier_in_strict_mode_without_dynamic_loading()
    {
        var registry = CreateStrictRegistry();

        // The type loads from a real assembly, but strict mode must not resolve or register it.
        var metadata = registry.GetMessageMetadata(typeof(EndpointConfiguration).AssemblyQualifiedName);

        Assert.That(metadata, Is.Null);
    }

    [Test]
    public void Should_return_metadata_for_registered_identifier_in_strict_mode()
    {
        var registry = CreateStrictRegistry();

        var metadata = registry.GetMessageMetadata(typeof(MyMessage).AssemblyQualifiedName);

        Assert.That(metadata.MessageType, Is.EqualTo(typeof(MyMessage)));
    }

    static void AssertStrictModeExceptionGuidance(Exception exception)
    {
        var message = exception.Message;

        Assert.That(message, Does.Contain("reflection-based features are disabled")
            .And.Contain("Ensure one of the following registration paths is used:")
            .And.Contain("1. Register the message type with its hierarchy before the endpoint starts: call 'AddMessageType<TMessage>()' in code that the NServiceBus source generator intercepts, or call 'RegisterMessageTypeWithHierarchy'.")
            .And.Contain("2. If '")
            .And.Contain("register the handler or saga with 'AddHandler<T>()' or 'AddSaga<T>()' in code that the NServiceBus source generator intercepts.")
            .And.Contain("In either case, ensure")
            .And.Contain("implements either 'IMessage', 'IEvent' or 'ICommand'")
            .And.Contain("Unobtrusive Mode")
            .And.Contain("set the 'NServiceBusReflectionEnabled' MSBuild property to 'true'"));
    }

    static MessageMetadataRegistry CreateStrictRegistry()
    {
        var registry = new MessageMetadataRegistry();
        registry.RegisterMessageTypeWithHierarchy(typeof(MyMessage), [typeof(IMessage)]);
        registry.Initialize(new Conventions().IsMessageType, true);
        return registry;
    }

    IDisposable switchScope;

    public class MyMessage : IMessage;
    public class MyOtherMessage : IMessage;
}
