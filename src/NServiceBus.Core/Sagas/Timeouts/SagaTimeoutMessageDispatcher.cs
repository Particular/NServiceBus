#nullable enable

namespace NServiceBus;

using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using DelayedDelivery;
using Hosting;
using Microsoft.Extensions.DependencyInjection;
using Pipeline;
using Routing;
using Sagas;
using Settings;
using Support;
using Transport;

/// <summary>
/// Dispatches a timeout message from stored bytes, so what is sent is what was stored. Used when a timeout is rescheduled.
/// </summary>
static class SagaTimeoutMessageDispatcher
{
    public static Task Dispatch(IBehaviorContext context, SagaTimeoutRecord timeout)
    {
        var services = context.Builder;
        var destination = services.GetRequiredService<ReceiveAddresses>().MainReceiveAddress;
        var hostInformation = services.GetRequiredService<HostInformation>();
        var endpointName = services.GetRequiredService<IReadOnlySettings>().EndpointName();

        var transportMessageId = CombGuid.Generate().ToString();
        var headers = new Dictionary<string, string>(timeout.Headers)
        {
            [Headers.MessageId] = transportMessageId,
            [Headers.MessageIntent] = nameof(MessageIntent.Send),
            [Headers.ContentType] = timeout.ContentType,
            [Headers.ReplyToAddress] = destination,
            [Headers.OriginatingMachine] = RuntimeEnvironment.MachineName,
            [Headers.OriginatingEndpoint] = endpointName,
            [Headers.OriginatingHostId] = hostInformation.HostId.ToString("N"),
            [SagaTimeoutHeaders.TimeoutId] = timeout.TimeoutId,
            [SagaTimeoutHeaders.MessageId] = timeout.MessageId
        };

        if (context.Extensions.TryGet<IncomingMessage>(out var incoming))
        {
            headers[Headers.RelatedTo] = incoming.MessageId;
            if (incoming.Headers.TryGetValue(Headers.ConversationId, out var conversationId))
            {
                headers[Headers.ConversationId] = conversationId;
            }

            headers[Headers.CorrelationId] = incoming.Headers.TryGetValue(Headers.CorrelationId, out var correlationId) ? correlationId : incoming.MessageId;
        }
        else
        {
            headers[Headers.CorrelationId] = transportMessageId;
        }

        ContextPropagation.PropagateContextToHeaders(Activity.Current, headers);

        var message = new OutgoingMessage(transportMessageId, headers, timeout.Payload);
        var routingContext = new RoutingContext(message, new UnicastRoutingStrategy(destination), context);
        routingContext.Extensions.Set(new DispatchProperties { DoNotDeliverBefore = new DoNotDeliverBefore(timeout.DueAt) });
        return ((IRoutingContext)routingContext).InvokePipeline();
    }
}
