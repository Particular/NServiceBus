#nullable enable

namespace MessageMapperTests;

using System;
using NServiceBus;
using NServiceBus.MessageInterfaces.MessageMapper.Reflection;
using NUnit.Framework;

[TestFixture]
public class When_mapping_with_trimming_safe_mapper
{
    [Test]
    public void Initialize_is_a_noop_and_does_not_throw()
    {
        var mapper = new TrimmingSafeMessageMapper();

        Assert.DoesNotThrow(() => mapper.Initialize(null));
        Assert.DoesNotThrow(() => mapper.Initialize([]));
        Assert.DoesNotThrow(() => mapper.Initialize([typeof(IInterfaceWithOnlyProperties)]));
    }

    [Test]
    public void GetMappedTypeFor_returns_the_same_concrete_type()
    {
        var mapper = new TrimmingSafeMessageMapper();

        Assert.That(mapper.GetMappedTypeFor(typeof(ConcreteMessage)), Is.SameAs(typeof(ConcreteMessage)));
    }

    [Test]
    public void GetMappedTypeFor_for_interface_throws_not_supported()
    {
        var mapper = new TrimmingSafeMessageMapper();

        // Failing here keeps the deserialization error actionable instead of letting the serializer fail opaquely
        // later on an interface it cannot target.
        var ex = Assert.Throws<NotSupportedException>(() => mapper.GetMappedTypeFor(typeof(IInterfaceWithOnlyProperties)));

        Assert.That(ex!.Message, Does.Contain("not supported").And.Contain("does not generate proxies"));
    }

    [Test]
    public void GetMappedTypeFor_by_name_returns_null()
    {
        var mapper = new TrimmingSafeMessageMapper();

        Assert.That(mapper.GetMappedTypeFor(typeof(ConcreteMessage).FullName!), Is.Null);
    }

    [Test]
    public void CreateInstance_for_concrete_type_returns_an_instance()
    {
        var mapper = new TrimmingSafeMessageMapper();

        var instance = mapper.CreateInstance(typeof(ConcreteMessage));

        Assert.That(instance, Is.InstanceOf<ConcreteMessage>());
    }

    [Test]
    public void CreateInstance_generic_for_concrete_type_returns_an_instance()
    {
        var mapper = new TrimmingSafeMessageMapper();

        var instance = mapper.CreateInstance<ConcreteMessage>();

        Assert.That(instance, Is.InstanceOf<ConcreteMessage>());
    }

    [Test]
    public void CreateInstance_generic_with_action_applies_the_action()
    {
        var mapper = new TrimmingSafeMessageMapper();

        var instance = mapper.CreateInstance<ConcreteMessage>(m => m.SomeProperty = "hello");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(instance, Is.InstanceOf<ConcreteMessage>());
            Assert.That(instance.SomeProperty, Is.EqualTo("hello"));
        }
    }

    [Test]
    public void CreateInstance_invokes_the_public_parameterless_constructor()
    {
        var mapper = new TrimmingSafeMessageMapper();

        var instance = mapper.CreateInstance<MessageWithConstructorAndInitializer>();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(instance.CtorInvoked, Is.True);
            Assert.That(instance.InitializedProperty, Is.EqualTo("initialized"));
        }
    }

    [Test]
    public void CreateInstance_with_action_invokes_the_public_parameterless_constructor_before_the_action()
    {
        var mapper = new TrimmingSafeMessageMapper();

        var instance = mapper.CreateInstance<MessageWithConstructorAndInitializer>(m => m.SomeProperty = m.InitializedProperty);

        Assert.That(instance.SomeProperty, Is.EqualTo("initialized"));
    }

    [Test]
    public void CreateInstance_for_type_without_public_parameterless_constructor_returns_an_uninitialized_instance()
    {
        var mapper = new TrimmingSafeMessageMapper();

        var instance = (MessageWithoutParameterlessConstructor)mapper.CreateInstance(typeof(MessageWithoutParameterlessConstructor));

        Assert.That(instance.Value, Is.Null);
    }

    [Test]
    public void CreateInstance_for_struct_returns_a_default_instance()
    {
        var mapper = new TrimmingSafeMessageMapper();

        var instance = mapper.CreateInstance(typeof(SampleMessageStruct));

        Assert.That(instance, Is.EqualTo(default(SampleMessageStruct)));
    }

    [Test]
    public void CreateInstance_for_interface_throws_not_supported()
    {
        var mapper = new TrimmingSafeMessageMapper();

        var ex = Assert.Throws<NotSupportedException>(() => mapper.CreateInstance(typeof(IInterfaceWithOnlyProperties)));

        Assert.That(ex!.Message, Does.Contain("not supported").And.Contain("does not generate proxies"));
    }

    [Test]
    public void CreateInstance_generic_for_interface_throws_not_supported()
    {
        var mapper = new TrimmingSafeMessageMapper();

        Assert.Throws<NotSupportedException>(() => mapper.CreateInstance<IInterfaceWithOnlyProperties>());
    }

    [Test]
    public void CreateInstance_for_abstract_type_throws_not_supported()
    {
        var mapper = new TrimmingSafeMessageMapper();

        Assert.Throws<NotSupportedException>(() => mapper.CreateInstance(typeof(AbstractMessage)));
    }

    public interface IInterfaceWithOnlyProperties : IMessage
    {
        string SomeProperty { get; set; }
    }

    public class ConcreteMessage : IMessage
    {
        public string? SomeProperty { get; set; }
    }

    public class MessageWithConstructorAndInitializer : IMessage
    {
        public MessageWithConstructorAndInitializer() => CtorInvoked = true;

        public bool CtorInvoked { get; }

        public string InitializedProperty { get; set; } = "initialized";

        public string? SomeProperty { get; set; }
    }

    public class MessageWithoutParameterlessConstructor(string value) : IMessage
    {
        public string? Value { get; } = value;
    }

    public struct SampleMessageStruct
    {
        public int Value { get; set; }
    }

    public abstract class AbstractMessage
    {
        public string? SomeProperty { get; set; }
    }
}