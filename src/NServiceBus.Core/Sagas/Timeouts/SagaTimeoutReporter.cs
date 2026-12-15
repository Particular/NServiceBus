#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Pipeline;
using Sagas;
using ServicePlatform;

/// <summary>
/// Reports saga timeout changes to the timeout management queue of ServiceControl. The events are added to the outgoing operations of the message being processed.
/// </summary>
sealed class SagaTimeoutReporter
{
    SagaTimeoutReporter()
    {
    }

    public SagaTimeoutReporter(ServicePlatformChannel timeoutChannel, string endpointName, Guid hostId, string controlQueue, string timeoutManagementQueue, bool controlCommands = true)
    {
        // An endpoint that cannot take control commands says so and has no control queue.
        this.controlCommands = controlCommands ? null : false;
        this.endpointName = endpointName;
        this.hostId = hostId.ToString();
        this.controlQueue = controlCommands ? controlQueue : string.Empty;
        TimeoutManagementQueue = timeoutManagementQueue;
        ControlQueue = controlCommands ? controlQueue : null;
        requested = timeoutChannel.CreateSender(SagaTimeoutsJsonContext.Default.TimeoutRequestedDto);
        rescheduled = timeoutChannel.CreateSender(SagaTimeoutsJsonContext.Default.TimeoutRescheduledDto);
        canceled = timeoutChannel.CreateSender(SagaTimeoutsJsonContext.Default.TimeoutCanceledDto);
        triggered = timeoutChannel.CreateSender(SagaTimeoutsJsonContext.Default.TimeoutTriggeredDto);
        rejected = timeoutChannel.CreateSender(SagaTimeoutsJsonContext.Default.TimeoutChangeRejectedDto);
        completed = timeoutChannel.CreateSender(SagaTimeoutsJsonContext.Default.SagaCompletedDto);
        started = timeoutChannel.CreateSender(SagaTimeoutsJsonContext.Default.EndpointStartedDto);
        IsEnabled = true;
    }

    public static SagaTimeoutReporter Disabled { get; } = new();

    public bool IsEnabled { get; }

    public string? TimeoutManagementQueue { get; }

    public string? ControlQueue { get; }

    static readonly Dictionary<string, string> ProtocolHeaders = new() { [SagaTimeoutHeaders.Protocol] = SagaTimeoutHeaders.ProtocolHeaderValue };

    public async Task ReportChanges(IBehaviorContext context, SagaMetadata metadata, IContainSagaData entity, IReadOnlyList<SagaTimeoutChange> changes, string? operationId = null)
    {
        if (!IsEnabled)
        {
            return;
        }

        var sagaType = metadata.SagaType.FullName!;
        var now = DateTimeOffset.UtcNow;
        foreach (var change in changes)
        {
            var record = change.Record;
            var routing = record is not null && record.Headers.TryGetValue(SagaTimeoutHeaders.Routing, out var routingValue) ? routingValue : null;
            var version = record?.Version ?? 0;

            switch (change.Kind)
            {
                case SagaTimeoutChangeKind.Requested:
                    await requested!.Send(new TimeoutRequestedDto
                    {
                        TimeoutId = change.TimeoutId,
                        Version = version,
                        EndpointName = endpointName!,
                        HostId = hostId!,
                        SagaType = sagaType,
                        SagaId = entity.Id,
                        SentUtc = now,
                        ControlQueue = controlQueue!,
                        ControlCommands = controlCommands,
                        Routing = routing,
                        OperationId = operationId,
                        TimeoutType = record!.TypeName,
                        DueUtc = record.DueAt,
                        TimeoutMessageId = record.MessageId,
                        CorrelationValue = GetCorrelationValue(metadata, entity),
                        Payload = ToPayload(record)
                    }, SagaTimeoutWireNames.TimeoutRequested, ProtocolHeaders, context).ConfigureAwait(false);
                    break;
                case SagaTimeoutChangeKind.Rescheduled:
                    await rescheduled!.Send(new TimeoutRescheduledDto
                    {
                        TimeoutId = change.TimeoutId,
                        Version = version,
                        EndpointName = endpointName!,
                        HostId = hostId!,
                        SagaType = sagaType,
                        SagaId = entity.Id,
                        SentUtc = now,
                        ControlQueue = controlQueue!,
                        ControlCommands = controlCommands,
                        Routing = routing,
                        OperationId = operationId,
                        TimeoutType = record!.TypeName,
                        DueUtc = record.DueAt,
                        TimeoutMessageId = record.MessageId,
                        Payload = ToPayload(record)
                    }, SagaTimeoutWireNames.TimeoutRescheduled, ProtocolHeaders, context).ConfigureAwait(false);
                    break;
                case SagaTimeoutChangeKind.Canceled:
                    await canceled!.Send(new TimeoutCanceledDto { TimeoutId = change.TimeoutId, Version = version, EndpointName = endpointName!, HostId = hostId!, SagaType = sagaType, SagaId = entity.Id, SentUtc = now, ControlQueue = controlQueue!, ControlCommands = controlCommands, Routing = routing, OperationId = operationId }, SagaTimeoutWireNames.TimeoutCanceled, ProtocolHeaders, context).ConfigureAwait(false);
                    break;
                case SagaTimeoutChangeKind.Triggered:
                    await triggered!.Send(new TimeoutTriggeredDto { TimeoutId = change.TimeoutId, Version = version, EndpointName = endpointName!, HostId = hostId!, SagaType = sagaType, SagaId = entity.Id, SentUtc = now, ControlQueue = controlQueue!, ControlCommands = controlCommands, Routing = routing, OperationId = operationId }, SagaTimeoutWireNames.TimeoutTriggered, ProtocolHeaders, context).ConfigureAwait(false);
                    break;
                case SagaTimeoutChangeKind.Rejected:
                    await rejected!.Send(new TimeoutChangeRejectedDto
                    {
                        TimeoutId = change.TimeoutId,
                        Version = version,
                        EndpointName = endpointName!,
                        HostId = hostId!,
                        SagaType = sagaType,
                        SagaId = entity.Id,
                        SentUtc = now,
                        ControlQueue = controlQueue!,
                        ControlCommands = controlCommands,
                        Routing = routing,
                        OperationId = operationId,
                        Reason = change.RejectedReason!,
                        RequestedChange = change.RequestedChange!
                    }, SagaTimeoutWireNames.TimeoutChangeRejected, ProtocolHeaders, context).ConfigureAwait(false);
                    break;
                default:
                    throw new InvalidOperationException($"Unknown change {change.Kind}");
            }
        }
    }

    public Task ReportRejection(IBehaviorContext context, string sagaType, Guid sagaId, string timeoutId, long version, string reason, string requestedChange, string? operationId, string? routing) =>
        !IsEnabled
            ? Task.CompletedTask
            : rejected!.Send(new TimeoutChangeRejectedDto
            {
                TimeoutId = timeoutId,
                Version = version,
                EndpointName = endpointName!,
                HostId = hostId!,
                SagaType = sagaType,
                SagaId = sagaId,
                SentUtc = DateTimeOffset.UtcNow,
                ControlQueue = controlQueue!,
                ControlCommands = controlCommands,
                Routing = routing,
                OperationId = operationId,
                Reason = reason,
                RequestedChange = requestedChange
            }, SagaTimeoutWireNames.TimeoutChangeRejected, ProtocolHeaders, context);

    /// <summary>
    /// Reports a rejection of a message that cannot reach a handler, outside of any message processing.
    /// </summary>
    public Task ReportRejection(string sagaType, Guid sagaId, string timeoutId, long version, string reason, string requestedChange, string? operationId, string? routing, System.Threading.CancellationToken cancellationToken = default) =>
        !IsEnabled
            ? Task.CompletedTask
            : rejected!.Send(new TimeoutChangeRejectedDto
            {
                TimeoutId = timeoutId,
                Version = version,
                EndpointName = endpointName!,
                HostId = hostId!,
                SagaType = sagaType,
                SagaId = sagaId,
                SentUtc = DateTimeOffset.UtcNow,
                ControlQueue = controlQueue!,
                ControlCommands = controlCommands,
                Routing = routing,
                OperationId = operationId,
                Reason = reason,
                RequestedChange = requestedChange
            }, SagaTimeoutWireNames.TimeoutChangeRejected, ProtocolHeaders, cancellationToken);

    public Task ReportSagaCompleted(IBehaviorContext context, SagaMetadata metadata, IContainSagaData entity) =>
        !IsEnabled
            ? Task.CompletedTask
            : completed!.Send(new SagaCompletedDto
            {
                EndpointName = endpointName!,
                HostId = hostId!,
                SagaType = metadata.SagaType.FullName!,
                SagaId = entity.Id,
                SentUtc = DateTimeOffset.UtcNow
            }, SagaTimeoutWireNames.SagaCompleted, ProtocolHeaders, context);

    public Task ReportEndpointStarted(System.Threading.CancellationToken cancellationToken = default) =>
        started!.Send(new EndpointStartedDto
        {
            EndpointName = endpointName!,
            HostId = hostId!,
            SentUtc = DateTimeOffset.UtcNow,
            Protocol = SagaTimeoutHeaders.ProtocolHeaderValue,
            ControlCommands = controlCommands
        }, SagaTimeoutWireNames.EndpointStarted, ProtocolHeaders, cancellationToken);

    static SagaTimeoutPayloadDto ToPayload(SagaTimeoutRecord record) => new() { ContentType = record.ContentType, Bytes = record.Payload.ToArray() };

    static string? GetCorrelationValue(SagaMetadata metadata, IContainSagaData entity) =>
        metadata.TryGetCorrelationProperty(out var property) ? property.Accessor.AccessFrom(entity)?.ToString() : null;

    readonly string? endpointName;
    readonly string? hostId;
    readonly string? controlQueue;
    readonly bool? controlCommands;
    readonly ServicePlatformSender<TimeoutRequestedDto>? requested;
    readonly ServicePlatformSender<TimeoutRescheduledDto>? rescheduled;
    readonly ServicePlatformSender<TimeoutCanceledDto>? canceled;
    readonly ServicePlatformSender<TimeoutTriggeredDto>? triggered;
    readonly ServicePlatformSender<TimeoutChangeRejectedDto>? rejected;
    readonly ServicePlatformSender<SagaCompletedDto>? completed;
    readonly ServicePlatformSender<EndpointStartedDto>? started;
}
