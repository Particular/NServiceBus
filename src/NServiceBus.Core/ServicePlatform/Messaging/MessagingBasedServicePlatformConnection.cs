#nullable enable

namespace NServiceBus;

using System.Collections.Generic;
using NServiceBus.ServicePlatform;
using NServiceBus.Settings;
using NServiceBus.Transport;

class MessagingBasedServicePlatformConnection : ServicePlatformConnection
{
    const string DefaultServiceControlErrorInstanceQueue = "Particular.ServiceControl";

    internal MessagingBasedServicePlatformConnection(
        Configuration platformConfiguration,
        IMessageDispatcher messageDispatcher,
        ReceiveAddresses? receiveAddresses = null
    )
    {
        details = platformConfiguration.ConnectionDetails;
        PrimaryInstance = new MessagingBasedServicePlatformChannel(
        messageDispatcher,
        new(platformConfiguration.ServiceControlQueue),
        receiveAddresses?.MainReceiveAddress);
    }

    readonly IReadOnlyDictionary<string, string> details;

    public override ServicePlatformChannel PrimaryInstance { get; }

    internal override string? GetConnectionDetail(string key) => details.GetValueOrDefault(key);

    internal static void Defaults(SettingsHolder settings)
        => settings.SetDefault(ServiceControlQueueSettingKey, DefaultServiceControlErrorInstanceQueue);

    internal static Configuration GetConfiguration(IReadOnlySettings settings) => new()
    {
        ServiceControlQueue = settings.Get<string>(ServiceControlQueueSettingKey),
        ConnectionDetails = settings.GetOrDefault<Dictionary<string, string>>(ConnectionDetailsSettingKey) ?? []
    };

    internal class Configuration
    {
        public required string ServiceControlQueue { get; init; }

        public IReadOnlyDictionary<string, string> ConnectionDetails { get; init; } = new Dictionary<string, string>();
    }

    internal const string ConnectionDetailsSettingKey = "ServicePlatform.ConnectionDetails";
    internal const string ServiceControlQueueSettingKey = "ServicePlatform.ServiceControlQueue";
}
