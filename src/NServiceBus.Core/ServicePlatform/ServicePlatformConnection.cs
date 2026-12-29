#nullable enable

namespace NServiceBus.ServicePlatform;
/// <summary>
/// Provides communication channels between the endpoint and the Particular Service Platform.
/// </summary>
public abstract class ServicePlatformConnection
{
    /// <summary>
    /// A communication channel between the endpoint and the Primary ServiceControl instance.
    /// </summary>
    public abstract ServicePlatformChannel PrimaryInstance { get; }

    /// <summary>
    /// Returns an optional entry of the connection details of the platform, or null when the platform did not provide it.
    /// </summary>
    internal virtual string? GetConnectionDetail(string key) => null;
}
