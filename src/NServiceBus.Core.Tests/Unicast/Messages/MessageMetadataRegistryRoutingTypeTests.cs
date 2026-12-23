namespace NServiceBus.Unicast.Tests;

using System;
using System.Reflection;
using System.Reflection.Emit;
using Core.Tests;
using NUnit.Framework;
using Unicast.Messages;

[TestFixture]
public class MessageMetadataRegistryRoutingTypeTests
{
    [Test]
    public void Should_resolve_registered_type_by_assembly_qualified_name()
    {
        var registry = CreateRegistry(typeof(RoutedEvent));

        Assert.That(registry.GetRegisteredRoutingType(typeof(RoutedEvent).AssemblyQualifiedName!), Is.EqualTo(typeof(RoutedEvent)));
    }

    [Test]
    public void Should_resolve_registered_type_by_full_name_and_assembly_name_with_another_version()
    {
        var registry = CreateRegistry(typeof(RoutedEvent));

        Assert.That(registry.GetRegisteredRoutingType(WithAnotherVersion(typeof(RoutedEvent))), Is.EqualTo(typeof(RoutedEvent)));
    }

    [Test]
    public void Should_resolve_a_type_registered_twice()
    {
        var registry = CreateRegistry(typeof(RoutedEvent), typeof(RoutedEvent));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(registry.GetRegisteredRoutingType(typeof(RoutedEvent).AssemblyQualifiedName!), Is.EqualTo(typeof(RoutedEvent)));
            Assert.That(registry.GetRegisteredRoutingType(WithAnotherVersion(typeof(RoutedEvent))), Is.EqualTo(typeof(RoutedEvent)));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Should_not_resolve_an_assembly_qualified_name_that_distinct_types_share(bool registerOriginalFirst)
    {
        var registry = CreateRegistryWithCopy(registerOriginalFirst);

        Assert.That(registry.GetRegisteredRoutingType(typeof(RoutedEvent).AssemblyQualifiedName!), Is.Null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Should_not_resolve_a_full_name_that_distinct_types_share(bool registerOriginalFirst)
    {
        var registry = CreateRegistryWithCopy(registerOriginalFirst);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(registry.GetRegisteredRoutingType(WithAnotherVersion(typeof(RoutedEvent))), Is.Null);
            Assert.That(registry.GetRegisteredRoutingType(typeof(RoutedEvent).FullName!), Is.Null);
        }
    }

    [Test]
    public void Should_keep_a_shared_assembly_qualified_name_ambiguous_when_a_type_is_registered_again()
    {
        var registry = CreateRegistry(typeof(RoutedEvent), CopyOfRoutedEvent(), typeof(RoutedEvent));

        Assert.That(registry.GetRegisteredRoutingType(typeof(RoutedEvent).AssemblyQualifiedName!), Is.Null);
    }

    [Test]
    public void Should_make_a_name_ambiguous_when_a_distinct_type_is_registered_after_initialization()
    {
        var registry = CreateRegistry(typeof(RoutedEvent));

        registry.RegisterMessageTypeWithHierarchy(CopyOfRoutedEvent(), []);

        Assert.That(registry.GetRegisteredRoutingType(typeof(RoutedEvent).AssemblyQualifiedName!), Is.Null);
    }

    [Test]
    public void Should_not_match_a_type_whose_name_contains_an_escaped_comma_in_another_assembly()
    {
        var registeredType = DefineEventWithCommaInName("EventsB");
        Assert.That(registeredType.AssemblyQualifiedName, Does.StartWith(@"N.A\,B, EventsB,"));

        var registry = CreateRegistry(registeredType);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(registry.GetRegisteredRoutingType(registeredType.AssemblyQualifiedName!), Is.EqualTo(registeredType));
            Assert.That(registry.GetRegisteredRoutingType(registeredType.FullName!), Is.EqualTo(registeredType));
            Assert.That(registry.GetRegisteredRoutingType(WithAnotherVersion(registeredType)), Is.EqualTo(registeredType));
            Assert.That(registry.GetRegisteredRoutingType(@"N.A\,B, EventsA, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"), Is.Null);
        }
    }

    [Test]
    public void Should_not_get_a_routing_type_before_the_registry_is_initialized()
    {
        var registry = new MessageMetadataRegistry();
        registry.RegisterMessageTypeWithHierarchy(typeof(RoutedEvent), []);

        Assert.That(() => registry.GetRoutingType(typeof(RoutedEvent).AssemblyQualifiedName!), Throws.InvalidOperationException);
    }

    [Test]
    [NonParallelizable]
    public void Should_propagate_the_load_failure_for_a_missing_assembly_when_reflection_is_enabled()
    {
        var registry = CreateRegistry();

        using (ReflectionEnabledSwitch.Set(true))
        {
            Assert.That(() => registry.GetRoutingType("Missing.Event, Missing.Assembly"), Throws.TypeOf<System.IO.FileNotFoundException>());
        }
    }

    [Test]
    public void Should_get_the_registered_routing_type()
    {
        var registry = CreateRegistry(typeof(RoutedEvent));

        Assert.That(registry.GetRoutingType(WithAnotherVersion(typeof(RoutedEvent))), Is.EqualTo(typeof(RoutedEvent)));
    }

    [Test]
    [NonParallelizable]
    public void Should_load_an_unregistered_routing_type_by_name_when_reflection_is_enabled()
    {
        var registry = CreateRegistry();

        using (ReflectionEnabledSwitch.Set(true))
        {
            Assert.That(registry.GetRoutingType(typeof(RoutedEvent).AssemblyQualifiedName!), Is.EqualTo(typeof(RoutedEvent)));
        }
    }

    [Test]
    [NonParallelizable]
    public void Should_load_a_routing_type_that_the_conventions_reject_without_registering_metadata()
    {
        var registry = new MessageMetadataRegistry();
        registry.Initialize(_ => false, allowDynamicTypeLoading: false);

        using (ReflectionEnabledSwitch.Set(true))
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(registry.GetRoutingType(typeof(RoutedEvent).AssemblyQualifiedName!), Is.EqualTo(typeof(RoutedEvent)));
                Assert.That(registry.GetAllMessages(), Is.Empty);
                Assert.That(registry.TryGetMessageMetadata(typeof(RoutedEvent).AssemblyQualifiedName!, out _), Is.False);
            }
        }
    }

    [Test]
    [NonParallelizable]
    public void Should_throw_for_an_unregistered_routing_type_when_reflection_is_disabled()
    {
        var registry = CreateRegistry();

        using (ReflectionEnabledSwitch.Set(false))
        {
            Assert.That(() => registry.GetRoutingType(typeof(RoutedEvent).AssemblyQualifiedName!),
                Throws.TypeOf<TypeLoadException>().With.Message.Contains("RegisterMessageTypeWithHierarchy"));
        }
    }

    [Test]
    [NonParallelizable]
    public void Should_throw_for_an_ambiguous_routing_type_when_reflection_is_disabled()
    {
        var registry = CreateRegistryWithCopy(registerOriginalFirst: true);

        using (ReflectionEnabledSwitch.Set(false))
        {
            Assert.That(() => registry.GetRoutingType(typeof(RoutedEvent).AssemblyQualifiedName!), Throws.TypeOf<TypeLoadException>());
        }
    }

    // C# cannot declare a type name with a comma, so the type is emitted.
    static Type DefineEventWithCommaInName(string assemblyName)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(assemblyName), AssemblyBuilderAccess.Run);
        var type = assembly.DefineDynamicModule(assemblyName).DefineType("N.A,B", TypeAttributes.Public | TypeAttributes.Class, typeof(object), [typeof(IEvent)]);
        return type.CreateType();
    }

    static MessageMetadataRegistry CreateRegistryWithCopy(bool registerOriginalFirst)
    {
        var copy = CopyOfRoutedEvent();
        return registerOriginalFirst
            ? CreateRegistry(typeof(RoutedEvent), copy)
            : CreateRegistry(copy, typeof(RoutedEvent));
    }

    static Type CopyOfRoutedEvent()
    {
        var copy = TypesInAnotherLoadContext.GetCopyOf(typeof(RoutedEvent));
        Assert.That(copy, Is.Not.EqualTo(typeof(RoutedEvent)));
        Assert.That(copy.AssemblyQualifiedName, Is.EqualTo(typeof(RoutedEvent).AssemblyQualifiedName));
        return copy;
    }

    static MessageMetadataRegistry CreateRegistry(params Type[] messageTypes)
    {
        var registry = new MessageMetadataRegistry();
        foreach (var messageType in messageTypes)
        {
            registry.RegisterMessageTypeWithHierarchy(messageType, []);
        }

        registry.Initialize(_ => true, allowDynamicTypeLoading: false);
        return registry;
    }

    static string WithAnotherVersion(Type type) =>
        $"{type.FullName}, {type.Assembly.GetName().Name}, Version=9.9.9.9, Culture=neutral, PublicKeyToken=null";

    public class RoutedEvent : IEvent;
}
