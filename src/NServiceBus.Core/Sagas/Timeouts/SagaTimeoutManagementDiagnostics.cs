#nullable enable

namespace NServiceBus;

using System.Collections.Generic;

sealed record SagaTimeoutManagementDiagnostics
{
    public required bool PersistenceSupportsTimeoutManagement { get; init; }
    public required bool DisabledForEndpoint { get; init; }
    public required Dictionary<string, SagaTimeoutSagaDiagnostics> Sagas { get; init; }
    public required bool ReportingToServiceControl { get; init; }
    public string? TimeoutManagementQueue { get; init; }
    public string? ControlQueue { get; init; }
    public bool ControlCommands { get; init; }
    public required string Protocol { get; init; }
    public required bool ConsistentConfiguration { get; init; }
}

sealed record SagaTimeoutSagaDiagnostics
{
    public required bool TimeoutManagementEnabled { get; init; }
    public string? DisabledReason { get; init; }
    public required bool UsesManagementApis { get; init; }
}
