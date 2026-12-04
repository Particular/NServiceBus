#nullable enable

namespace NServiceBus.Core.Tests.Host;

using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

[TestFixture]
public class ExternallyManagedContainerMessageSessionIntegrationTests
{
    [Test]
    public void Should_auto_register_deferred_message_session()
    {
        var services = new ServiceCollection();
        var endpointConfiguration = CreateEndpointConfiguration();

        _ = EndpointExternallyManaged.Create(endpointConfiguration, services);

        using var provider = services.BuildServiceProvider();
        var messageSession = provider.GetRequiredService<IMessageSession>();

        Assert.That(messageSession, Is.Not.Null);
    }

    [Test]
    public void Deferred_message_session_should_honor_cancellation_before_start()
    {
        var services = new ServiceCollection();
        var endpointConfiguration = CreateEndpointConfiguration();

        _ = EndpointExternallyManaged.Create(endpointConfiguration, services);

        using var provider = services.BuildServiceProvider();
        var messageSession = provider.GetRequiredService<IMessageSession>();
        using var cts = new System.Threading.CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAsync(Is.InstanceOf<OperationCanceledException>(), async () => await messageSession.Send(new object(), new SendOptions(), cts.Token));
    }

    [Test]
    public async Task Should_unregister_endpoint_log_slot_when_service_provider_is_disposed()
    {
        var storageDirectory = Path.Combine(Path.GetTempPath(), $"{nameof(ExternallyManagedContainerMessageSessionIntegrationTests)}-{Guid.NewGuid():N}");
        var services = new ServiceCollection();
        var endpointConfiguration = CreateEndpointConfiguration(storageDirectory);

        var startableEndpoint = EndpointExternallyManaged.Create(endpointConfiguration, services);
        var slot = endpointConfiguration.Settings.Get<HostingComponent.Settings>().GetOrCreateEndpointLogSlot();

        try
        {
            var provider = services.BuildServiceProvider();
            var endpointInstance = await startableEndpoint.Start(provider);
#pragma warning disable CS0618 // Type or member is obsolete
            await endpointInstance.Stop();
#pragma warning restore CS0618 // Type or member is obsolete

            await provider.DisposeAsync();

            Assert.That(slot.IsFactoryRegistered, Is.False);
        }
        finally
        {
            if (Directory.Exists(storageDirectory))
            {
                Directory.Delete(storageDirectory, true);
            }
        }
    }

    static EndpointConfiguration CreateEndpointConfiguration(string? storageDirectory = null)
    {
        var endpointConfiguration = new EndpointConfiguration($"{nameof(ExternallyManagedContainerMessageSessionIntegrationTests)}-{Guid.NewGuid():N}");
        endpointConfiguration.UseSerialization<SystemJsonSerializer>();
        endpointConfiguration.UseTransport(storageDirectory is null ? new LearningTransport() : new LearningTransport { StorageDirectory = storageDirectory });

        var scanner = endpointConfiguration.AssemblyScanner();
        scanner.Disable = true;
        return endpointConfiguration;
    }
}
