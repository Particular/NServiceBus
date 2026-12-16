#nullable enable

namespace NServiceBus.Core.Tests.Host;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NServiceBus;
using NServiceBus.Transport;
using NUnit.Framework;

[TestFixture]
public class ServiceCollectionExtensions_AddEndpoint_Tests
{
    [Test]
    public void Should_register_single_endpoint_without_identifier()
    {
        var services = new ServiceCollection();

        Assert.DoesNotThrow(() => services.AddNServiceBusEndpoint(CreateConfig("Sales")));
    }

    [Test]
    public void Should_register_single_endpoint_with_identifier()
    {
        var services = new ServiceCollection();

        Assert.DoesNotThrow(() => services.AddNServiceBusEndpoint(CreateConfig("Sales"), "sales-key"));
    }

    [Test]
    public void Should_throw_when_first_endpoint_has_no_identifier_and_second_has_one()
    {
        var services = new ServiceCollection();

        services.AddNServiceBusEndpoint(CreateConfig("Sales"));

        var ex = Assert.Throws<InvalidOperationException>(() => services.AddNServiceBusEndpoint(CreateConfig("Billing"), "billing-key"));

        Assert.That(ex!.Message, Does.Contain("each endpoint must provide an endpointIdentifier"));
    }

    [Test]
    public void Should_throw_when_first_endpoint_has_identifier_and_second_has_none()
    {
        var services = new ServiceCollection();

        services.AddNServiceBusEndpoint(CreateConfig("Sales"), "sales-key");

        var ex = Assert.Throws<InvalidOperationException>(() => services.AddNServiceBusEndpoint(CreateConfig("Billing")));

        Assert.That(ex!.Message, Does.Contain("each endpoint must provide an endpointIdentifier"));
    }

    [Test]
    public void Should_register_multiple_endpoints_when_all_have_identifiers()
    {
        var services = new ServiceCollection();

        services.AddNServiceBusEndpoint(CreateConfig("Sales"), "sales-key");

        Assert.DoesNotThrow(() => services.AddNServiceBusEndpoint(CreateConfig("Billing"), "billing-key"));
    }

    [Test]
    public void Should_throw_when_multiple_endpoints_have_duplicate_identifiers()
    {
        var services = new ServiceCollection();

        services.AddNServiceBusEndpoint(CreateConfig("Sales"), "shared-key");

        var ex = Assert.Throws<InvalidOperationException>(() => services.AddNServiceBusEndpoint(CreateConfig("Billing"), "shared-key"));

        Assert.That(ex!.Message, Does.Contain("An endpoint with the identifier 'shared-key' has already been registered"));
    }

    [Test]
    public void Should_throw_when_transport_not_specified()
    {
        var services = new ServiceCollection();

        var ex = Assert.Throws<Exception>(() =>
        {
            var endpointConfiguration = new EndpointConfiguration("Billing");
            endpointConfiguration.UseSerialization<SystemJsonSerializer>();

            services.AddNServiceBusEndpoint(endpointConfiguration);
        });

        Assert.That(ex!.Message, Does.Contain("A transport has not been configured. Use 'EndpointConfiguration.UseTransport()' to specify a transport"));
    }

    [Test]
    public void Should_throw_when_multiple_endpoints_assembly_scanning_enabled()
    {
        var services = new ServiceCollection();

        services.AddNServiceBusEndpoint(CreateConfig("Sales"), "Sales");

        var ex = Assert.Throws<InvalidOperationException>(() => services.AddNServiceBusEndpoint(CreateConfig("Billing", assemblyScanningEnabled: true), "Billing"));

        Assert.That(ex!.Message, Does.Contain("When multiple endpoints are registered, each endpoint must disable assembly scanning (cfg.AssemblyScanner().Disable = true) and explicitly register its handlers and sagas using the corresponding registrations methods like AddHandler<T>(), AddSaga<T>() etc. The following endpoints have assembly scanning enabled: 'Billing'."));
    }

    [Test]
    public void Should_throw_when_same_transport_instance_is_used_by_two_endpoints()
    {
        var transport = new LearningTransport();
        var services = new ServiceCollection();

        services.AddNServiceBusEndpoint(CreateConfig("Sales", transport: transport), "Sales");

        var ex = Assert.Throws<InvalidOperationException>(() => services.AddNServiceBusEndpoint(CreateConfig("Billing", transport: transport), "Billing"));

        Assert.That(ex!.Message, Does.Contain("This transport instance is already used by endpoint 'Sales'. Each endpoint requires its own transport instance."));
    }

    [Test]
    public void Should_accept_distinct_transport_instances_that_are_equal()
    {
        var services = new ServiceCollection();

        services.AddNServiceBusEndpoint(CreateConfig("Sales", transport: new AlwaysEqualTransport()), "Sales");

        Assert.DoesNotThrow(() => services.AddNServiceBusEndpoint(CreateConfig("Billing", transport: new AlwaysEqualTransport()), "Billing"));
    }

    [Test]
    public async Task Should_unregister_endpoint_log_slots_when_service_provider_is_disposed()
    {
        var storageDirectory = Path.Combine(Path.GetTempPath(), $"{nameof(ServiceCollectionExtensions_AddEndpoint_Tests)}-{Guid.NewGuid():N}");
        var services = new ServiceCollection();
        var salesConfig = CreateConfig("Sales", storageDirectory: storageDirectory);
        var billingConfig = CreateConfig("Billing", storageDirectory: storageDirectory);
        services.AddNServiceBusEndpoint(salesConfig, "Sales");
        services.AddNServiceBusEndpoint(billingConfig, "Billing");
        var salesSlot = salesConfig.Settings.Get<HostingComponent.Settings>().GetOrCreateEndpointLogSlot();
        var billingSlot = billingConfig.Settings.Get<HostingComponent.Settings>().GetOrCreateEndpointLogSlot();

        try
        {
            var serviceProvider = services.BuildServiceProvider();
            var hostedServices = serviceProvider.GetServices<IHostedService>().Cast<IHostedLifecycleService>().ToArray();
            foreach (var hostedService in hostedServices)
            {
                await hostedService.StartingAsync(CancellationToken.None);
                await hostedService.StartAsync(CancellationToken.None);
            }

            foreach (var hostedService in hostedServices)
            {
                await hostedService.StopAsync(CancellationToken.None);
            }

            await serviceProvider.DisposeAsync();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(salesSlot.IsFactoryRegistered, Is.False);
                Assert.That(billingSlot.IsFactoryRegistered, Is.False);
            }
        }
        finally
        {
            if (Directory.Exists(storageDirectory))
            {
                Directory.Delete(storageDirectory, true);
            }
        }
    }

    // Distinct instances are equal by Equals and GetHashCode, so only reference identity tells them apart.
    sealed class AlwaysEqualTransport() : TransportDefinition(TransportTransactionMode.ReceiveOnly, true, true, true)
    {
        public override Task<TransportInfrastructure> Initialize(HostSettings hostSettings, ReceiveSettings[] receivers, string[] sendingAddresses, CancellationToken cancellationToken = default) => throw new NotImplementedException();

        public override IReadOnlyCollection<TransportTransactionMode> GetSupportedTransactionModes() => [TransportTransactionMode.ReceiveOnly];

        public override bool Equals(object? obj) => obj is AlwaysEqualTransport;

        public override int GetHashCode() => 42;
    }

    static EndpointConfiguration CreateConfig(string endpointName, bool assemblyScanningEnabled = false, string? storageDirectory = null, TransportDefinition? transport = null)
    {
        var config = new EndpointConfiguration(endpointName);
        config.UseSerialization<SystemJsonSerializer>();
        config.UseTransport(transport ?? (storageDirectory is null ? new LearningTransport() : new LearningTransport { StorageDirectory = storageDirectory }));
        config.AssemblyScanner().Disable = !assemblyScanningEnabled;
        return config;
    }
}