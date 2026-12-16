#nullable enable

namespace NServiceBus.Configuration.AdvancedExtensibility;

using System;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Settings;

/// <summary>
/// Advanced extensibility entry point for adapter-layer hosts that need to pre-create the keyed
/// service collection adapter used by a keyed NServiceBus endpoint, and for raw-mode hosts that
/// isolate the services of a transport in a keyed service collection.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class KeyedServicesSettingsExtensions
{
    /// <summary>
    /// Returns the keyed service collection adapter stored on <paramref name="settings"/>, creating and
    /// storing a new one that wraps <paramref name="services"/> under <paramref name="serviceKey"/> on
    /// the first call. Subsequent calls return the existing adapter.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static IServiceCollection GetOrCreateKeyedServiceCollection(this SettingsHolder settings, IServiceCollection services, object serviceKey)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(serviceKey);

        if (settings.GetOrDefault<KeyedServiceCollectionAdapter>() is { } existing)
        {
            return existing;
        }

        var adapter = new KeyedServiceCollectionAdapter(services, serviceKey);
        settings.Set(adapter);
        return adapter;
    }

    /// <summary>
    /// Creates a keyed service collection that wraps <paramref name="services"/> under <paramref name="serviceKey"/>.
    /// Services added to the returned collection are registered in <paramref name="services"/> under the key and do not
    /// replace or hide services registered under other keys or without a key.
    /// </summary>
    /// <remarks>
    /// A raw-mode host passes the returned collection to <see cref="Transport.TransportDefinition.ConfigureServices"/> and
    /// later uses <see cref="GetKeyedServiceProvider"/> to create the provider it assigns to <see cref="Transport.HostSettings.ServiceProvider"/>.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static IServiceCollection CreateKeyedServiceCollection(this IServiceCollection services, object serviceKey)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(serviceKey);

        return new KeyedServiceCollectionAdapter(services, serviceKey);
    }

    /// <summary>
    /// Returns a service provider that resolves the services registered through <paramref name="keyedServices"/> without a key.
    /// Services that are not registered through <paramref name="keyedServices"/> are resolved from <paramref name="serviceProvider"/>,
    /// preferring services registered under the key of <paramref name="keyedServices"/>.
    /// </summary>
    /// <remarks>
    /// The returned provider does not own <paramref name="serviceProvider"/>. Disposing it does not dispose <paramref name="serviceProvider"/>.
    /// </remarks>
    /// <param name="serviceProvider">The provider built from the service collection that <paramref name="keyedServices"/> wraps.</param>
    /// <param name="keyedServices">A keyed service collection returned by <see cref="CreateKeyedServiceCollection"/> or <see cref="GetOrCreateKeyedServiceCollection"/>.</param>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static IServiceProvider GetKeyedServiceProvider(this IServiceProvider serviceProvider, IServiceCollection keyedServices)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(keyedServices);

        if (keyedServices is not KeyedServiceCollectionAdapter adapter)
        {
            throw new ArgumentException($"The service collection must be created by '{nameof(CreateKeyedServiceCollection)}' or '{nameof(GetOrCreateKeyedServiceCollection)}'.", nameof(keyedServices));
        }

        return new KeyedServiceProviderAdapter(serviceProvider, adapter.ServiceKey, adapter);
    }
}