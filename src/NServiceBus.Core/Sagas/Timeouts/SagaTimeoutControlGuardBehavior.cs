#nullable enable

namespace NServiceBus;

using System;
using System.Text.Json;
using System.Threading.Tasks;
using Pipeline;
using Sagas;

/// <summary>
/// Runs before the outbox, so a rejected message leaves no outbox record and the persistence routing is known before the first connection opens.
/// It rejects control messages on the main queue and other messages on the control queue as unrecoverable, checks the protocol, and applies the
/// persistence routing of a control command.
/// </summary>
sealed class SagaTimeoutControlGuardBehavior(string? controlReceiverName, ISagaTimeoutRouting? routing, SagaTimeoutReporter reporter)
    : IBehavior<ITransportReceiveContext, ITransportReceiveContext>
{
    public async Task Invoke(ITransportReceiveContext context, Func<ITransportReceiveContext, Task> next)
    {
        var headers = context.Message.Headers;
        var isControl = headers.TryGetValue(Headers.InfrastructureMessage, out var marker) && string.Equals(marker, bool.TrueString, StringComparison.OrdinalIgnoreCase);
        var receivedOnControlQueue = controlReceiverName is not null && context.Extensions.TryGet<ReceivedByMainPipelineReceiver>(out var receiver) && receiver.Name == controlReceiverName;

        if (isControl != receivedOnControlQueue)
        {
            throw new SagaTimeoutControlException(isControl
                ? $"Message '{context.Message.MessageId}' is a saga timeout control message but was received on the main input queue."
                : $"Message '{context.Message.MessageId}' is not a saga timeout control message but was received on the control queue.");
        }

        if (!isControl)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        if (!headers.TryGetValue(SagaTimeoutHeaders.Protocol, out var protocol) || !protocol.StartsWith($"{SagaTimeoutHeaders.ProtocolName}/{SagaTimeoutHeaders.ProtocolMajor}.", StringComparison.Ordinal))
        {
            throw new SagaTimeoutControlException($"Control message '{context.Message.MessageId}' has unsupported protocol '{protocol}'. This endpoint speaks '{SagaTimeoutHeaders.ProtocolHeaderValue}'.");
        }

        if (routing is not null)
        {
            if (!headers.TryGetValue(SagaTimeoutHeaders.Routing, out var routingValue))
            {
                // The handler cannot run without routing, because the storage session cannot be opened for the right storage, so the rejection is reported from here.
                await ReportRoutingMissing(context).ConfigureAwait(false);
                return;
            }

            routing.ApplyRouting(routingValue, context.Extensions);
        }

        await next(context).ConfigureAwait(false);
    }

    async Task ReportRoutingMissing(ITransportReceiveContext context)
    {
        var wireName = context.Message.Headers.TryGetValue(Headers.EnclosedMessageTypes, out var types) ? types.Split(';')[0] : null;
        try
        {
            switch (wireName)
            {
                case SagaTimeoutWireNames.RescheduleTimeout:
                    var reschedule = JsonSerializer.Deserialize(context.Message.Body.Span, SagaTimeoutsJsonContext.Default.RescheduleTimeoutCommandDto) ?? throw new JsonException("The body is null.");
                    await reporter.ReportRejection(reschedule.SagaType, reschedule.SagaId, reschedule.TimeoutId, 0, "routingMissing", "reschedule", reschedule.OperationId, null, context.CancellationToken).ConfigureAwait(false);
                    break;
                case SagaTimeoutWireNames.CancelTimeout:
                    var cancel = JsonSerializer.Deserialize(context.Message.Body.Span, SagaTimeoutsJsonContext.Default.CancelTimeoutCommandDto) ?? throw new JsonException("The body is null.");
                    await reporter.ReportRejection(cancel.SagaType, cancel.SagaId, cancel.TimeoutId, 0, "routingMissing", "cancel", cancel.OperationId, null, context.CancellationToken).ConfigureAwait(false);
                    break;
                default:
                    throw new SagaTimeoutControlException($"Control message '{context.Message.MessageId}' has unknown message type '{wireName}'.");
            }
        }
        catch (JsonException e)
        {
            throw new SagaTimeoutControlException($"The body of control message '{context.Message.MessageId}' is not a valid '{wireName}' command.", e);
        }
    }
}
