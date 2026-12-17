#nullable enable

namespace NServiceBus;

using System;
using System.Linq;
using System.Threading.Tasks;
using Pipeline;
using Sagas;
using Unicast.Messages;

/// <summary>
/// Applies the saga timeout control commands inside the handler stage, so the storage session, the outbox and the persistence behaviors of the pipeline apply.
/// </summary>
sealed class SagaTimeoutControlProcessor(
    ISagaPersister persister,
    SagaTimeoutBehaviorDependencies timeouts,
    SagaMetadataCollection sagas,
    SagaTimeoutSerializer serializer,
    MessageMetadataRegistry messageMetadataRegistry)
{
    public Task Reschedule(RescheduleTimeoutCommandDto command, IMessageHandlerContext context) =>
        Apply(new Command(true, command.OperationId, command.SagaType, command.SagaId, command.TimeoutId, command.ExpectedVersion, command.DueUtc, command.Payload), (IInvokeHandlerContext)context);

    public Task Cancel(CancelTimeoutCommandDto command, IMessageHandlerContext context) =>
        Apply(new Command(false, command.OperationId, command.SagaType, command.SagaId, command.TimeoutId, command.ExpectedVersion, default, null), (IInvokeHandlerContext)context);

    async Task Apply(Command command, IInvokeHandlerContext context)
    {
        context.Headers.TryGetValue(SagaTimeoutHeaders.Routing, out var routingHeader);

        var metadata = sagas.FirstOrDefault(s => s.SagaType.FullName == command.SagaType);
        if (metadata is null)
        {
            await Reject(context, command, "sagaNotFound", routingHeader).ConfigureAwait(false);
            return;
        }

        var storageSession = context.SynchronizedStorageSession;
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

    Task Reject(IInvokeHandlerContext context, Command command, string reason, string? routingHeader, long version = 0) =>
        timeouts.Reporter.ReportRejection(context, command.SagaType, command.SagaId, command.TimeoutId, version, reason, command.IsReschedule ? "reschedule" : "cancel", command.OperationId, routingHeader);

    readonly record struct Command(bool IsReschedule, string OperationId, string SagaType, Guid SagaId, string TimeoutId, long ExpectedVersion, DateTimeOffset DueUtc, SagaTimeoutPayloadDto? Payload);
}

sealed class RescheduleTimeoutHandler(SagaTimeoutControlProcessor processor) : IHandleMessages<RescheduleTimeoutCommandDto>
{
    public Task Handle(RescheduleTimeoutCommandDto message, IMessageHandlerContext context) => processor.Reschedule(message, context);
}

sealed class CancelTimeoutHandler(SagaTimeoutControlProcessor processor) : IHandleMessages<CancelTimeoutCommandDto>
{
    public Task Handle(CancelTimeoutCommandDto message, IMessageHandlerContext context) => processor.Cancel(message, context);
}
