#nullable enable

namespace NServiceBus;

/// <summary>
/// Endpoint-wide state of saga timeout management, resolved from the persistence configuration at startup.
/// </summary>
sealed class SagaTimeoutManagement(bool persistenceSupportsTimeoutManagement)
{
    public bool PersistenceSupportsTimeoutManagement { get; } = persistenceSupportsTimeoutManagement;

    public static SagaTimeoutManagement Create(StorageType.SagasOptions? options) => new(options is { SupportsTimeoutManagement: true });
}
