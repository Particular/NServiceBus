#nullable enable

namespace NServiceBus;

using System;
using System.Text.Json.Serialization;

/// <summary>
/// The endpoint to ServiceControl events of the saga timeouts protocol, serialized as camelCase JSON. Readers ignore unknown fields.
/// </summary>
static class SagaTimeoutWireNames
{
    public const string TimeoutRequested = "NServiceBus.SagaTimeouts.TimeoutRequested";
    public const string TimeoutRescheduled = "NServiceBus.SagaTimeouts.TimeoutRescheduled";
    public const string TimeoutCanceled = "NServiceBus.SagaTimeouts.TimeoutCanceled";
    public const string TimeoutTriggered = "NServiceBus.SagaTimeouts.TimeoutTriggered";
    public const string TimeoutChangeRejected = "NServiceBus.SagaTimeouts.TimeoutChangeRejected";
    public const string SagaCompleted = "NServiceBus.SagaTimeouts.SagaCompleted";
    public const string EndpointStarted = "NServiceBus.SagaTimeouts.EndpointStarted";
    public const string RescheduleTimeout = "NServiceBus.SagaTimeouts.RescheduleTimeout";
    public const string CancelTimeout = "NServiceBus.SagaTimeouts.CancelTimeout";
}

sealed class SagaTimeoutPayloadDto
{
    public required string ContentType { get; init; }
    public required byte[] Bytes { get; init; }
}

abstract class SagaTimeoutEventDto
{
    public required string TimeoutId { get; init; }
    public required long Version { get; init; }
    public required string EndpointName { get; init; }
    public required string HostId { get; init; }
    public required string SagaType { get; init; }
    public required Guid SagaId { get; init; }
    public required DateTimeOffset SentUtc { get; init; }
    public required string ControlQueue { get; init; }
    public string? Routing { get; init; }
    public string? OperationId { get; init; }
    public bool? ControlCommands { get; init; }
}

sealed class TimeoutRequestedDto : SagaTimeoutEventDto
{
    public required string TimeoutType { get; init; }
    public required DateTimeOffset DueUtc { get; init; }
    public required string TimeoutMessageId { get; init; }
    public string? CorrelationValue { get; init; }
    public required SagaTimeoutPayloadDto Payload { get; init; }
}

sealed class TimeoutRescheduledDto : SagaTimeoutEventDto
{
    public required string TimeoutType { get; init; }
    public required DateTimeOffset DueUtc { get; init; }
    public required string TimeoutMessageId { get; init; }
    public required SagaTimeoutPayloadDto Payload { get; init; }
}

sealed class TimeoutCanceledDto : SagaTimeoutEventDto;

sealed class TimeoutTriggeredDto : SagaTimeoutEventDto;

sealed class TimeoutChangeRejectedDto : SagaTimeoutEventDto
{
    public required string Reason { get; init; }
    public required string RequestedChange { get; init; }
}

sealed class SagaCompletedDto
{
    public required string EndpointName { get; init; }
    public required string HostId { get; init; }
    public required string SagaType { get; init; }
    public required Guid SagaId { get; init; }
    public required DateTimeOffset SentUtc { get; init; }
}

sealed class EndpointStartedDto
{
    public required string EndpointName { get; init; }
    public required string HostId { get; init; }
    public required DateTimeOffset SentUtc { get; init; }
    public required string Protocol { get; init; }
    public bool? ControlCommands { get; init; }
}

sealed class RescheduleTimeoutCommandDto
{
    public required string OperationId { get; init; }
    public required string SagaType { get; init; }
    public required Guid SagaId { get; init; }
    public required string TimeoutId { get; init; }
    public required long ExpectedVersion { get; init; }
    public required DateTimeOffset DueUtc { get; init; }
    public SagaTimeoutPayloadDto? Payload { get; init; }
}

sealed class CancelTimeoutCommandDto
{
    public required string OperationId { get; init; }
    public required string SagaType { get; init; }
    public required Guid SagaId { get; init; }
    public required string TimeoutId { get; init; }
    public required long ExpectedVersion { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, UseStringEnumConverter = false)]
[JsonSerializable(typeof(TimeoutRequestedDto))]
[JsonSerializable(typeof(TimeoutRescheduledDto))]
[JsonSerializable(typeof(TimeoutCanceledDto))]
[JsonSerializable(typeof(TimeoutTriggeredDto))]
[JsonSerializable(typeof(TimeoutChangeRejectedDto))]
[JsonSerializable(typeof(SagaCompletedDto))]
[JsonSerializable(typeof(EndpointStartedDto))]
[JsonSerializable(typeof(RescheduleTimeoutCommandDto))]
[JsonSerializable(typeof(CancelTimeoutCommandDto))]
sealed partial class SagaTimeoutsJsonContext : JsonSerializerContext;
