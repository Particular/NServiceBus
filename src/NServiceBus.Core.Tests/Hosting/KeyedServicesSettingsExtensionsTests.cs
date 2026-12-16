#nullable enable

namespace NServiceBus.Core.Tests.Host;

using System;
using Configuration.AdvancedExtensibility;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Settings;

[TestFixture]
public class KeyedServicesSettingsExtensionsTests
{
    [Test]
    public void Should_store_adapter_in_settings_and_return_it()
    {
        var settings = new SettingsHolder();
        var services = new ServiceCollection();

        var returned = settings.GetOrCreateKeyedServiceCollection(services, "endpoint-key");

        Assert.That(returned, Is.TypeOf<KeyedServiceCollectionAdapter>());

        var adapter = settings.GetOrDefault<KeyedServiceCollectionAdapter>();
        Assert.That(adapter, Is.SameAs(returned));
        Assert.That(adapter!.Inner, Is.SameAs(services));
        Assert.That(adapter.ServiceKey.BaseKey, Is.EqualTo("endpoint-key"));
    }

    [Test]
    public void Should_return_existing_adapter_on_repeat_call()
    {
        var settings = new SettingsHolder();
        var services = new ServiceCollection();

        var first = settings.GetOrCreateKeyedServiceCollection(services, "endpoint-key");
        var second = settings.GetOrCreateKeyedServiceCollection(services, "endpoint-key");

        Assert.That(second, Is.SameAs(first));
    }

    [Test]
    public void Should_isolate_services_of_keyed_collections_with_different_keys()
    {
        var services = new ServiceCollection();
        var leftService = new IsolatedService();
        var rightService = new IsolatedService();

        var left = services.CreateKeyedServiceCollection("left");
        left.AddSingleton(leftService);
        var right = services.CreateKeyedServiceCollection("right");
        right.AddSingleton(rightService);

        using var serviceProvider = services.BuildServiceProvider();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(serviceProvider.GetKeyedServiceProvider(left).GetService<IsolatedService>(), Is.SameAs(leftService));
            Assert.That(serviceProvider.GetKeyedServiceProvider(right).GetService<IsolatedService>(), Is.SameAs(rightService));
            Assert.That(serviceProvider.GetService<IsolatedService>(), Is.Null);
        }
    }

    [Test]
    public void Should_resolve_services_registered_outside_the_keyed_collection_preferring_its_key()
    {
        var services = new ServiceCollection();
        var rootService = new SharedService();
        var leftService = new SharedService();
        services.AddSingleton(rootService);
        services.AddKeyedSingleton("left", leftService);

        var left = services.CreateKeyedServiceCollection("left");
        var right = services.CreateKeyedServiceCollection("right");

        using var serviceProvider = services.BuildServiceProvider();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(serviceProvider.GetKeyedServiceProvider(left).GetService<SharedService>(), Is.SameAs(leftService));
            Assert.That(serviceProvider.GetKeyedServiceProvider(right).GetService<SharedService>(), Is.SameAs(rootService));
        }
    }

    [Test]
    public void Should_create_provider_for_collection_stored_in_settings()
    {
        var services = new ServiceCollection();
        var service = new IsolatedService();

        var keyedServices = new SettingsHolder().GetOrCreateKeyedServiceCollection(services, "endpoint-key");
        keyedServices.AddSingleton(service);

        using var serviceProvider = services.BuildServiceProvider();

        Assert.That(serviceProvider.GetKeyedServiceProvider(keyedServices).GetService<IsolatedService>(), Is.SameAs(service));
    }

    [Test]
    public void Should_not_dispose_the_inner_provider_when_the_keyed_provider_is_disposed()
    {
        var services = new ServiceCollection();
        services.AddSingleton<DisposableService>();
        var keyedServices = services.CreateKeyedServiceCollection("left");

        using var serviceProvider = services.BuildServiceProvider();
        var service = serviceProvider.GetRequiredService<DisposableService>();

        (serviceProvider.GetKeyedServiceProvider(keyedServices) as IDisposable)?.Dispose();

        Assert.That(service.Disposed, Is.False);
    }

    [Test]
    public void Should_reject_collection_that_is_not_keyed()
    {
        using var serviceProvider = new ServiceCollection().BuildServiceProvider();

        Assert.Throws<ArgumentException>(() => serviceProvider.GetKeyedServiceProvider(new ServiceCollection()));
    }

    sealed class IsolatedService;

    sealed class SharedService;

    sealed class DisposableService : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }
}