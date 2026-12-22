#nullable enable

namespace NServiceBus;

using System;
using System.Text.Json;
using System.Threading.Tasks;
using Pipeline;
using Sagas;

/// <summary>
/// Accepts the <c>NServiceBus.InfrastructureMessage</c> marker only on the infrastructure receiver, the control receiver of saga timeouts, and
/// rejects every other message that carries it as unrecoverable. It is registered on every endpoint that receives messages, so no sender can make a
/// message skip the incoming mutators of Core by adding the header. It also rejects messages without the marker on the infrastructure receiver.
/// A control command without a body to deserialize is rejected too, because deserialization would skip it and it would be acknowledged without any handler running.
/// It runs before the outbox, so a rejected message leaves no outbox record and the persistence routing of a control command is known before a connection opens.
/// </summary>
sealed class InfrastructureMessageGuardBehavior(string? controlReceiverName, ISagaTimeoutRouting? routing, SagaTimeoutReporter reporter)
    : IBehavior<ITransportReceiveContext, ITransportReceiveContext>
{
    public Task Invoke(ITransportReceiveContext context, Func<ITransportReceiveContext, Task> next)
    {
        var headers = context.Message.Headers;
        var isInfrastructureMessage = headers.TryGetValue(Headers.InfrastructureMessage, out var marker) && string.Equals(marker, bool.TrueString, StringComparison.OrdinalIgnoreCase);
        var receivedOnInfrastructureReceiver = controlReceiverName is not null && context.Extensions.TryGet<ReceivedByMainPipelineReceiver>(out var receiver) && receiver.Name == controlReceiverName;

        if (isInfrastructureMessage != receivedOnInfrastructureReceiver)
        {
            throw new SagaTimeoutControlException(isInfrastructureMessage
                ? $"Message '{context.Message.MessageId}' is an infrastructure message ('{Headers.InfrastructureMessage}') but was received outside the infrastructure receiver."
                : $"Message '{context.Message.MessageId}' is not an infrastructure message but was received on the infrastructure receiver (the control queue of saga timeouts).");
        }

        // The common path is one header lookup and no allocation.
        return isInfrastructureMessage ? InvokeSagaTimeoutControl(context, next) : next(context);
    }

    async Task InvokeSagaTimeoutControl(ITransportReceiveContext context, Func<ITransportReceiveContext, Task> next)
    {
        var headers = context.Message.Headers;

        if (!headers.TryGetValue(SagaTimeoutHeaders.Protocol, out var protocol) || !protocol.StartsWith($"{SagaTimeoutHeaders.ProtocolName}/{SagaTimeoutHeaders.ProtocolMajor}.", StringComparison.Ordinal))
        {
            throw new SagaTimeoutControlException($"Control message '{context.Message.MessageId}' has unsupported protocol '{protocol}'. This endpoint speaks '{SagaTimeoutHeaders.ProtocolHeaderValue}'.");
        }

        // Deserialization skips an empty body, and any body of a message with the control message header, so no handler would run.
        if (context.Message.Body.IsEmpty || headers.ContainsKey(Headers.ControlMessageHeader))
        {
            throw new MessageDeserializationException($"Control message '{context.Message.MessageId}' has no body to deserialize: the body is empty or the message has the '{Headers.ControlMessageHeader}' header.");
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
