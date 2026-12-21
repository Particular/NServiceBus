#nullable enable

namespace NServiceBus;

using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Persistence;
using Pipeline;
using Sagas;
using Unicast.Messages;

/// <summary>
/// Applies the saga timeout control commands of ServiceControl in the receive pipeline, after the outbox and before deserialization, and rejects
/// control commands on the main queue and any other message on the control queue.
/// </summary>
sealed class SagaTimeoutControlBehavior(
    ISagaPersister persister,
    SagaTimeoutBehaviorDependencies timeouts,
    SagaMetadataCollection sagas,
    SagaTimeoutSerializer serializer,
    MessageMetadataRegistry messageMetadataRegistry,
    ISagaTimeoutRouting? routing,
    string? controlReceiverName) : IBehavior<IIncomingPhysicalMessageContext, IIncomingPhysicalMessageContext>
{
    public Task Invoke(IIncomingPhysicalMessageContext context, Func<IIncomingPhysicalMessageContext, Task> next)
    {
        var isControl = context.MessageHeaders.TryGetValue(SagaTimeoutHeaders.Control, out var marker) && string.Equals(marker, bool.TrueString, StringComparison.OrdinalIgnoreCase);
        var receivedOnControlQueue = controlReceiverName is not null && context.Extensions.TryGet<ReceivedByMainPipelineReceiver>(out var receiver) && receiver.Name == controlReceiverName;

        if (isControl != receivedOnControlQueue)
        {
            throw new SagaTimeoutControlException(isControl
                ? $"Message '{context.MessageId}' is a saga timeout control message but was received on the main input queue."
                : $"Message '{context.MessageId}' is not a saga timeout control message but was received on the control queue.");
        }

        return isControl ? Process(context) : next(context);
    }

    async Task Process(IIncomingPhysicalMessageContext context)
    {
        var headers = context.MessageHeaders;
        if (!headers.TryGetValue(Headers.ContentType, out var contentType) || contentType != SagaTimeoutHeaders.ControlContentType)
        {
            throw new SagaTimeoutControlException($"Control message '{context.MessageId}' has content type '{contentType}' instead of '{SagaTimeoutHeaders.ControlContentType}'.");
        }

        if (!headers.TryGetValue(SagaTimeoutHeaders.Protocol, out var protocol) || !protocol.StartsWith($"{SagaTimeoutHeaders.ProtocolName}/{SagaTimeoutHeaders.ProtocolMajor}.", StringComparison.Ordinal))
        {
            throw new SagaTimeoutControlException($"Control message '{context.MessageId}' has unsupported protocol '{protocol}'. This endpoint speaks '{SagaTimeoutHeaders.ProtocolHeaderValue}'.");
        }

        var wireName = headers.TryGetValue(Headers.EnclosedMessageTypes, out var types) ? types.Split(';')[0] : null;
        var body = context.Message.Body;

        Command command;
        try
        {
            command = wireName switch
            {
                SagaTimeoutWireNames.RescheduleTimeout => FromReschedule(JsonSerializer.Deserialize(body.Span, SagaTimeoutsJsonContext.Default.RescheduleTimeoutCommandDto) ?? throw new JsonException("The body is null.")),
                SagaTimeoutWireNames.CancelTimeout => FromCancel(JsonSerializer.Deserialize(body.Span, SagaTimeoutsJsonContext.Default.CancelTimeoutCommandDto) ?? throw new JsonException("The body is null.")),
                _ => throw new SagaTimeoutControlException($"Control message '{context.MessageId}' has unknown message type '{wireName}'.")
            };
        }
        catch (JsonException e)
        {
            throw new SagaTimeoutControlException($"The body of control message '{context.MessageId}' is not a valid '{wireName}' command.", e);
        }

        headers.TryGetValue(SagaTimeoutHeaders.Routing, out var routingHeader);
        if (routing is not null)
        {
            if (routingHeader is null)
            {
                await Reject(context, command, "routingMissing", null).ConfigureAwait(false);
                return;
            }

            routing.ApplyRouting(routingHeader, context.Extensions);
        }

        var metadata = sagas.FirstOrDefault(s => s.SagaType.FullName == command.SagaType);
        if (metadata is null)
        {
            await Reject(context, command, "sagaNotFound", routingHeader).ConfigureAwait(false);
            return;
        }

        var storageSession = context.Builder.GetService<ICompletableSynchronizedStorageSession>() ?? NoOpCompletableSynchronizedStorageSession.Instance;
        await using (storageSession.ConfigureAwait(false))
        {
            var outboxTransaction = context.Extensions.TryGet<Outbox.IOutboxTransaction>(out var transaction) ? transaction : NoOpOutboxTransaction.Instance;
            await storageSession.Open(outboxTransaction, context.Extensions.Get<Transport.TransportTransaction>(), context.Extensions, context.CancellationToken).ConfigureAwait(false);

            var entity = await metadata.Loader.Load(persister, command.SagaId.ToString(), storageSession, context.Extensions, context.CancellationToken).ConfigureAwait(false);
            if (entity is null)
            {
                await Reject(context, command, "sagaNotFound", routingHeader).ConfigureAwait(false);
                return;
            }

            var session = timeouts.CreateSession(metadata, storageSession, context.Extensions, false, null);
            if (!session.IsActive)
            {
                await Reject(context, command, "unsupported", routingHeader).ConfigureAwait(false);
                return;
            }

            var timeout = await session.Get(entity.Id, command.TimeoutId, context.CancellationToken).ConfigureAwait(false);
            if (timeout is null)
            {
                await Reject(context, command, "timeoutNotFound", routingHeader).ConfigureAwait(false);
                return;
            }

            if (timeout.Version != command.ExpectedVersion)
            {
                await Reject(context, command, "versionMismatch", routingHeader, timeout.Version).ConfigureAwait(false);
                return;
            }

            if (command.IsReschedule)
            {
                if (command.Payload is not null && !IsValidPayload(timeout, command.Payload))
                {
                    await Reject(context, command, "invalidPayload", routingHeader, timeout.Version).ConfigureAwait(false);
                    return;
                }

                session.RescheduleFromControl(timeout, command.DueUtc, command.Payload);
            }
            else
            {
                _ = await session.Cancel(entity.Id, command.TimeoutId, context.CancellationToken).ConfigureAwait(false);
            }

            // The saga is updated even though its data did not change, so the change takes part in the concurrency control of the saga.
            await persister.Update(entity, storageSession, context.Extensions, context.CancellationToken).ConfigureAwait(false);
            var toDispatch = await session.Apply(entity.Id, context.CancellationToken).ConfigureAwait(false);
            foreach (var rescheduled in toDispatch)
            {
                await SagaTimeoutMessageDispatcher.Dispatch(context, rescheduled).ConfigureAwait(false);
            }

            await timeouts.Reporter.ReportChanges(context, metadata, entity, session.Changes, command.OperationId).ConfigureAwait(false);
            await storageSession.CompleteAsync(context.CancellationToken).ConfigureAwait(false);
        }
    }

    bool IsValidPayload(SagaTimeoutRecord timeout, SagaTimeoutPayloadDto payload)
    {
        try
        {
            var metadata = messageMetadataRegistry.GetMessageMetadata(timeout.TypeName);
            _ = serializer.Deserialize(payload.Bytes, payload.ContentType, metadata.MessageType);
            return true;
        }
#pragma warning disable PS0019 // Any serializer failure means the payload is invalid
        catch (Exception)
#pragma warning restore PS0019
        {
            return false;
        }
    }

    Task Reject(IIncomingPhysicalMessageContext context, Command command, string reason, string? routingHeader, long version = 0) =>
        timeouts.Reporter.ReportRejection(context, command.SagaType, command.SagaId, command.TimeoutId, version, reason, command.IsReschedule ? "reschedule" : "cancel", command.OperationId, routingHeader);

    static Command FromReschedule(RescheduleTimeoutCommandDto dto) => new(true, dto.OperationId, dto.SagaType, dto.SagaId, dto.TimeoutId, dto.ExpectedVersion, dto.DueUtc, dto.Payload);

    static Command FromCancel(CancelTimeoutCommandDto dto) => new(false, dto.OperationId, dto.SagaType, dto.SagaId, dto.TimeoutId, dto.ExpectedVersion, default, null);

    readonly record struct Command(bool IsReschedule, string OperationId, string SagaType, Guid SagaId, string TimeoutId, long ExpectedVersion, DateTimeOffset DueUtc, SagaTimeoutPayloadDto? Payload);
}
