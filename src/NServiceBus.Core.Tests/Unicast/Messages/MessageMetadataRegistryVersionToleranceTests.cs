namespace NServiceBus.Unicast.Tests;

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using Core.Tests.Logging;
using Logging;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Unicast.Messages;

// In the test host, Type.GetType ignores the requested version of the test assembly.
// Contracts emitted into a separate load context keep the runtime's version check in place.
[TestFixture]
public class MessageMetadataRegistryVersionToleranceTests
{
    [OneTimeSetUp]
    public void LoadContracts()
    {
        contractsContext = new ContractsLoadContext();
        contracts = contractsContext.LoadFromStream(EmitContracts(ContractsAssemblyName));
        movedContracts = contractsContext.LoadFromStream(EmitContracts(MovedContractsAssemblyName));
    }

    [OneTimeTearDown]
    public void UnloadContracts() => contractsContext.Unload();

    [SetUp]
    public void EnterContractsContext() => contextualReflectionScope = contractsContext.EnterContextualReflection();

    [TearDown]
    public void LeaveContractsContext() => contextualReflectionScope.Dispose();

    [Test]
    public void Exact_identifiers_of_a_newer_version_do_not_load()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Type.GetType(contracts.GetType("Contracts.OrderShipped").AssemblyQualifiedName), Is.Not.Null);
            Assert.That(Type.GetType(Newer("Contracts.OrderShipped")), Is.Null);
        }
    }

    [Test]
    public void Should_resolve_a_newer_version_on_a_cold_subscriber()
    {
        var registry = CreateRegistry(new Conventions().IsMessageType, allowDynamicTypeLoading: true);

        var metadata = registry.GetMessageMetadata(Newer("Contracts.OrderShipped"));

        Assert.That(metadata?.MessageType, Is.EqualTo(contracts.GetType("Contracts.OrderShipped")));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Should_resolve_newer_and_matching_versions_to_the_same_metadata_in_either_arrival_order(bool newerVersionFirst)
    {
        var registry = CreateRegistry(new Conventions().IsMessageType, allowDynamicTypeLoading: true);
        var orderShipped = contracts.GetType("Contracts.OrderShipped");

        MessageMetadata newer;
        MessageMetadata matching;
        if (newerVersionFirst)
        {
            newer = registry.GetMessageMetadata(Newer("Contracts.OrderShipped"));
            matching = registry.GetMessageMetadata(orderShipped.AssemblyQualifiedName);
        }
        else
        {
            matching = registry.GetMessageMetadata(orderShipped.AssemblyQualifiedName);
            newer = registry.GetMessageMetadata(Newer("Contracts.OrderShipped"));
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(newer?.MessageType, Is.EqualTo(orderShipped));
            Assert.That(matching, Is.SameAs(newer));
        }
    }

    [Test]
    public void Should_resolve_a_newer_concrete_type_when_only_one_of_its_interfaces_is_registered()
    {
        var registry = CreateRegistry(new Conventions().IsMessageType, allowDynamicTypeLoading: true);
        var orderShippedInterface = contracts.GetType("Contracts.IOrderShipped");
        registry.RegisterMessageTypes([orderShippedInterface]);

        var concrete = registry.GetMessageMetadata(Newer("Contracts.OrderShipped"));
        var registeredInterface = registry.GetMessageMetadata(Newer("Contracts.IOrderShipped"));
        var sharedInterface = registry.GetMessageMetadata(typeof(IIntegrationEvent).AssemblyQualifiedName);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(concrete?.MessageType, Is.EqualTo(contracts.GetType("Contracts.OrderShipped")));
            Assert.That(concrete?.MessageHierarchy, Does.Contain(orderShippedInterface).And.Contain(typeof(IIntegrationEvent)));
            Assert.That(registeredInterface?.MessageType, Is.EqualTo(orderShippedInterface));
            Assert.That(sharedInterface?.MessageType, Is.EqualTo(typeof(IIntegrationEvent)));
        }
    }

    [Test]
    public void Should_resolve_a_newer_derived_convention_based_interface_when_only_the_base_is_registered()
    {
        var conventions = new Conventions();
        conventions.DefineEventTypeConventions(t => t.Namespace == "Contracts" && t.Name.StartsWith("IItem"));
        var registry = CreateRegistry(conventions.IsMessageType, allowDynamicTypeLoading: true);
        var itemChanged = contracts.GetType("Contracts.IItemChanged");
        registry.RegisterMessageTypes([itemChanged]);

        var derived = registry.GetMessageMetadata(Newer("Contracts.IItemPriceChanged"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(derived?.MessageType, Is.EqualTo(contracts.GetType("Contracts.IItemPriceChanged")));
            Assert.That(derived?.MessageHierarchy, Does.Contain(itemChanged));
        }
    }

    [Test]
    public void Should_resolve_a_newer_version_before_a_registered_type_with_the_same_full_name()
    {
        var registry = CreateRegistry(new Conventions().IsMessageType, allowDynamicTypeLoading: true);
        registry.RegisterMessageTypes([movedContracts.GetType("Contracts.IOrderShipped")]);

        var metadata = registry.GetMessageMetadata(Newer("Contracts.IOrderShipped"));

        Assert.That(metadata?.MessageType, Is.EqualTo(contracts.GetType("Contracts.IOrderShipped")));
    }

    [Test]
    public void Should_resolve_nested_and_escaped_type_names_of_a_newer_version()
    {
        var registry = CreateRegistry(new Conventions().IsMessageType, allowDynamicTypeLoading: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(registry.GetMessageMetadata(Newer("Contracts.Outer+NestedEvent"))?.MessageType, Is.EqualTo(contracts.GetType("Contracts.Outer+NestedEvent")));
            Assert.That(registry.GetMessageMetadata(Newer("Contracts.Escaped\\,Event"))?.MessageType, Is.EqualTo(contracts.GetType("Contracts.Escaped\\,Event")));
        }
    }

    [Test]
    public void Should_resolve_generic_arguments_of_a_newer_version()
    {
        var registry = CreateRegistry(new Conventions().IsMessageType, allowDynamicTypeLoading: true);
        var genericEvent = typeof(GenericEvent<>).MakeGenericType(contracts.GetType("Contracts.OrderShipped"));

        var identifier = NewerContractsVersion(genericEvent.AssemblyQualifiedName);
        Assert.That(Type.GetType(identifier), Is.Null);

        var metadata = registry.GetMessageMetadata(identifier);

        Assert.That(metadata?.MessageType, Is.EqualTo(genericEvent));
    }

    [Test]
    public void Should_not_resolve_a_newer_version_with_a_different_culture()
    {
        var registry = CreateRegistry(new Conventions().IsMessageType, allowDynamicTypeLoading: true);
        var identifier = $"Contracts.OrderShipped, {ContractsAssemblyName}, Version={NewerVersion}, Culture=de, PublicKeyToken=null";

        Assert.That(registry.GetMessageMetadata(identifier), Is.Null);
    }

    [TestCase("Invalid[, MissingAssembly, Version=99.0.0.0")]
    [TestCase("Unknown.Type, MissingAssembly, Version=not-a-version")]
    [TestCase("Unknown.Type, MissingAssembly, Version=1.0.0.0")]
    [TestCase("Unknown.Type, MissingAssembly")]
    [TestCase("Contracts.Unknown, " + ContractsAssemblyName + ", Version=" + NewerVersion)]
    public void Should_return_null_for_identifiers_that_do_not_resolve(string identifier)
    {
        var registry = CreateRegistry(new Conventions().IsMessageType, allowDynamicTypeLoading: true);

        Assert.That(registry.GetMessageMetadata(identifier), Is.Null);
    }

    [Test]
    public void Should_not_log_a_warning_when_the_assembly_is_missing()
    {
        var registry = CreateRegistry(new Conventions().IsMessageType, allowDynamicTypeLoading: true);

        var entries = CaptureLogs(() => registry.GetMessageMetadata("Unknown.Type, MissingAssembly, Version=1.0.0.0"));

        Assert.That(Warnings(entries), Is.Empty);
    }

    [Test]
    public void Should_log_one_warning_and_resolve_a_registered_full_name_when_loading_without_version_fails()
    {
        var registry = CreateRegistry(new Conventions().IsMessageType, allowDynamicTypeLoading: true);
        var orderShippedInterface = contracts.GetType("Contracts.IOrderShipped");
        registry.RegisterMessageTypes([orderShippedInterface]);

        MessageMetadata metadata = null;
        var entries = CaptureLogs(() => metadata = registry.GetMessageMetadata($"Contracts.IOrderShipped, {FailingAssemblyName}, Version={NewerVersion}, Culture=neutral, PublicKeyToken=null"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(metadata?.MessageType, Is.EqualTo(orderShippedInterface));
            Assert.That(Warnings(entries), Has.Length.EqualTo(1));
        }
    }

    [Test]
    public void Should_resolve_only_registered_full_names_when_dynamic_type_loading_is_disabled()
    {
        var registry = CreateRegistry(new Conventions().IsMessageType, allowDynamicTypeLoading: false);
        var orderShippedInterface = contracts.GetType("Contracts.IOrderShipped");
        registry.RegisterMessageTypes([orderShippedInterface]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(registry.GetMessageMetadata(Newer("Contracts.OrderShipped")), Is.Null);
            Assert.That(registry.GetMessageMetadata(Newer("Contracts.IOrderShipped"))?.MessageType, Is.EqualTo(orderShippedInterface));
        }
    }

    static MessageMetadataRegistry CreateRegistry(Func<Type, bool> isMessageType, bool allowDynamicTypeLoading)
    {
        var registry = new MessageMetadataRegistry();
        registry.Initialize(isMessageType, allowDynamicTypeLoading);
        return registry;
    }

    static ConcurrentQueue<CapturedLogEntry> CaptureLogs(Action action)
    {
        var (serviceProvider, entries) = CapturingLoggerProvider.CreateServiceProvider();
        var slot = new EndpointLogSlot(nameof(MessageMetadataRegistryVersionToleranceTests), Guid.NewGuid().ToString("N"));
        LogManager.RegisterSlotFactory(slot, new MicrosoftLoggerFactoryAdapter(serviceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>()));
        try
        {
            using (LogManager.BeginSlotScope(slot))
            {
                action();
            }
        }
        finally
        {
            LogManager.UnregisterSlot(slot);
            serviceProvider.Dispose();
        }

        return entries;
    }

    static CapturedLogEntry[] Warnings(ConcurrentQueue<CapturedLogEntry> entries) =>
        [.. entries.Where(e => e.Level >= Microsoft.Extensions.Logging.LogLevel.Warning && e.Category.EndsWith(nameof(MessageMetadataRegistry)))];

    static string Newer(string typeName) => $"{typeName}, {ContractsAssemblyName}, Version={NewerVersion}, Culture=neutral, PublicKeyToken=null";

    static string NewerContractsVersion(string assemblyQualifiedName) =>
        assemblyQualifiedName.Replace($"{ContractsAssemblyName}, Version={ContractsVersion}", $"{ContractsAssemblyName}, Version={NewerVersion}");

    static MemoryStream EmitContracts(string assemblyName)
    {
        var assemblyBuilder = new PersistedAssemblyBuilder(new AssemblyName(assemblyName) { Version = new Version(ContractsVersion) }, typeof(object).Assembly);
        var module = assemblyBuilder.DefineDynamicModule(assemblyName);

        var orderShippedInterface = DefineInterface(module, "Contracts.IOrderShipped", typeof(IEvent));
        var orderShipped = module.DefineType("Contracts.OrderShipped", TypeAttributes.Public | TypeAttributes.Class, typeof(object), [orderShippedInterface, typeof(IIntegrationEvent)]);
        orderShipped.DefineDefaultConstructor(MethodAttributes.Public);
        orderShipped.CreateType();

        var itemChanged = DefineInterface(module, "Contracts.IItemChanged");
        DefineInterface(module, "Contracts.IItemPriceChanged", itemChanged);

        var outer = module.DefineType("Contracts.Outer", TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Abstract | TypeAttributes.Sealed);
        outer.DefineNestedType("NestedEvent", TypeAttributes.NestedPublic | TypeAttributes.Interface | TypeAttributes.Abstract, null, [typeof(IEvent)]).CreateType();
        outer.CreateType();

        DefineInterface(module, "Contracts.Escaped,Event", typeof(IEvent));

        var stream = new MemoryStream();
        assemblyBuilder.Save(stream);
        stream.Position = 0;
        return stream;
    }

    static TypeBuilder DefineInterface(ModuleBuilder module, string name, params Type[] interfaces)
    {
        var type = module.DefineType(name, TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract, null, interfaces);
        type.CreateType();
        return type;
    }

    ContractsLoadContext contractsContext;
    Assembly contracts;
    Assembly movedContracts;
    AssemblyLoadContext.ContextualReflectionScope contextualReflectionScope;

    const string ContractsAssemblyName = "VersionTolerance.Contracts";
    const string MovedContractsAssemblyName = "VersionTolerance.MovedContracts";
    const string FailingAssemblyName = "VersionTolerance.Failing";
    const string ContractsVersion = "1.0.0.0";
    const string NewerVersion = "1.1.0.0";

    public interface IIntegrationEvent : IEvent;

    public class GenericEvent<T> : IEvent;

    sealed class ContractsLoadContext() : AssemblyLoadContext(isCollectible: true)
    {
        static readonly Assembly[] SharedAssemblies = [typeof(IEvent).Assembly, typeof(MessageMetadataRegistry).Assembly, typeof(ContractsLoadContext).Assembly];

        protected override Assembly Load(AssemblyName assemblyName)
        {
            foreach (var shared in SharedAssemblies)
            {
                if (assemblyName.Name == shared.GetName().Name)
                {
                    return shared;
                }
            }

            if (assemblyName.Name == FailingAssemblyName && assemblyName.Version is null)
            {
                throw new BadImageFormatException("Simulated failure while loading without a version.");
            }

            return null;
        }
    }
}
