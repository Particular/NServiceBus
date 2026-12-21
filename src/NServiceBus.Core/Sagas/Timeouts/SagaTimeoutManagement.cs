#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Sagas;
using Settings;

/// <summary>
/// Endpoint-wide state of saga timeout management, resolved from the persistence configuration and the endpoint configuration at startup.
/// </summary>
sealed class SagaTimeoutManagement(bool persistenceSupportsTimeoutManagement, bool disabledForEndpoint, IReadOnlySet<Type> disabledTypes)
{
    public const string DisabledForEndpointKey = "Sagas.TimeoutManagement.DisabledForEndpoint";
    public const string DisabledSagaTypesKey = "Sagas.TimeoutManagement.DisabledSagaTypes";

    public bool PersistenceSupportsTimeoutManagement { get; } = persistenceSupportsTimeoutManagement;

    public bool DisabledForEndpoint { get; } = disabledForEndpoint;

    public IReadOnlySet<Type> DisabledSagaTypes { get; } = disabledTypes;

    public IReadOnlyDictionary<Type, string> PersistenceOptOuts => persistenceOptOuts;

    public static SagaTimeoutManagement Create(IReadOnlySettings settings, StorageType.SagasOptions? options)
    {
        var disabledTypes = settings.GetOrDefault<HashSet<Type>>(DisabledSagaTypesKey) ?? [];
        return new SagaTimeoutManagement(options is { SupportsTimeoutManagement: true }, settings.GetOrDefault<bool>(DisabledForEndpointKey), disabledTypes);
    }

    public SagaTimeoutManagementDiagnostics CreateDiagnostics(SagaMetadataCollection sagas, bool consistentConfiguration, bool reporting, string? timeoutManagementQueue, string controlQueue, bool routesControlCommands) => new()
    {
        PersistenceSupportsTimeoutManagement = PersistenceSupportsTimeoutManagement,
        DisabledForEndpoint = DisabledForEndpoint,
        Sagas = sagas.ToDictionary(s => s.SagaType.FullName!, s =>
        {
            var reason = GetUnavailableReason(s.SagaType, s.SagaEntityType);
            return new SagaTimeoutSagaDiagnostics { TimeoutManagementEnabled = reason is null, DisabledReason = reason, UsesManagementApis = s.UsesTimeoutManagementApis };
        }),
        ReportingToServiceControl = reporting,
        TimeoutManagementQueue = reporting ? timeoutManagementQueue : null,
        ControlQueue = reporting && routesControlCommands ? controlQueue : null,
        ControlCommands = reporting && routesControlCommands,
        Protocol = SagaTimeoutHeaders.ProtocolHeaderValue,
        ConsistentConfiguration = consistentConfiguration
    };

    public void OptOutByPersistence(Type sagaType, string reason) => persistenceOptOuts[sagaType] = reason;

    /// <summary>
    /// Returns why timeout management is not available for the saga, or null when the saga is managed.
    /// </summary>
    public string? GetUnavailableReason(Type sagaType, Type sagaDataType)
    {
        if (!PersistenceSupportsTimeoutManagement)
        {
            return "the saga persistence does not support timeout management";
        }

        if (DisabledForEndpoint)
        {
            return "timeout management is disabled for the endpoint by 'DisableTimeoutManagement()'";
        }

        if (DisabledSagaTypes.Contains(sagaType))
        {
            return "timeout management is disabled for the saga by 'DisableTimeoutManagement<TSaga>()'";
        }

        if (persistenceOptOuts.TryGetValue(sagaDataType, out var reason))
        {
            return $"the saga persistence disabled timeout management for the saga: {reason}";
        }

        return null;
    }

    readonly ConcurrentDictionary<Type, string> persistenceOptOuts = [];
}
