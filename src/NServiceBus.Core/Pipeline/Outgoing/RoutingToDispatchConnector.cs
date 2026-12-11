#nullable enable

namespace NServiceBus;

using System;
using System.Text;
using System.Threading.Tasks;
using Extensibility;
using Logging;
using Pipeline;
using Routing;
using Transport;

class RoutingToDispatchConnector : StageConnector<IRoutingContext, IDispatchContext>
{
    readonly IActivityFactory activityFactory;
    readonly EnvelopeWrapperRegistry? envelopeWrappers;
    readonly IServiceProvider? rootProvider;

    public RoutingToDispatchConnector(IActivityFactory activityFactory, EnvelopeWrapperRegistry? envelopeWrappers = null, IServiceProvider? rootProvider = null)
    {
        this.activityFactory = activityFactory;
        this.envelopeWrappers = envelopeWrappers;
        this.rootProvider = rootProvider;
    }

    public override Task Invoke(IRoutingContext context, Func<IDispatchContext, Task> stage)
    {
        var dispatchConsistency = DispatchConsistency.Default;
        if (context.GetOperationProperties().TryGet<State>(out var state) && state.ImmediateDispatch)
        {
            dispatchConsistency = DispatchConsistency.Isolated;
        }

        var outgoingMessage = context.Message;

        // The decision is made for one message ID, so an operation of another message never inherits it through the ContextBag parent chain.
        EnvelopeWrapDecision? wrapDecision = null;
        if (envelopeWrappers != null && context.Extensions.TryGet<EnvelopeWrapDecision>(EnvelopeWrapDecision.ContextBagKey, out var decision) && decision.MessageId == outgoingMessage.MessageId)
        {
            wrapDecision = decision;
        }

        // We only propagate receive properties when the message id matches the incoming message id.
        var receiveProperties =
            context.Extensions.TryGet(out IncomingMessage? incomingMessage) && string.Equals(incomingMessage.MessageId, outgoingMessage.MessageId, StringComparison.Ordinal)
                ? incomingMessage.ReceiveProperties
                : ReceiveProperties.Empty;

        var operations = new TransportOperation[context.RoutingStrategies.Count];
        var index = 0;
        // when there are more than one routing strategy we want to make sure each transport operation is independent
        var copySharedMutableMessageState = context.RoutingStrategies.Count > 1;
        foreach (var strategy in context.RoutingStrategies)
        {
            var transportOperation = context.ToTransportOperation(strategy, dispatchConsistency, copySharedMutableMessageState);
            if (wrapDecision != null)
            {
                transportOperation = Wrap(transportOperation, wrapDecision, context.Extensions);
            }

            foreach (var (propertyName, propertyValue) in receiveProperties)
            {
                //if dispatch property is not already set, set it
                _ = transportOperation.Properties.TryAdd(propertyName, propertyValue);
            }

            operations[index++] = transportOperation;
        }

        if (isDebugEnabled)
        {
            LogOutgoingOperations(operations);
        }

        // HINT: These tags get applied to the outgoing message activity, if present.
        if (context.Extensions.TryGetOutgoingPipelineActivity(out var activity))
        {
            ActivityDecorator.PromoteHeadersToTags(activity, outgoingMessage.Headers);

            // Append the destination to the span name: {operation} {MessageType} to {destination}
            // Only for send/reply (unicast); publish destination is already set at span creation.
            if (V11BehaviorSwitch.UseV11Behavior // removed in v11, see obsoletes-v10.cs
                && operations.Length == 1
                && operations[0].AddressTag is UnicastAddressTag unicastTag
                && outgoingMessage.Headers.TryGetValue(Headers.MessageIntent, out var intentString)
                && intentString is nameof(MessageIntent.Send) or nameof(MessageIntent.Reply))
            {
                activity.DisplayName = $"{activity.DisplayName} to {unicastTag.Destination}";
            }
        }

        if (dispatchConsistency == DispatchConsistency.Default && context.Extensions.TryGet<PendingTransportOperations>(out var pendingOperations))
        {
            pendingOperations.AddRange(operations);
            return Task.CompletedTask;
        }

        return stage(this.CreateDispatchContext(operations, context));
    }

    TransportOperation Wrap(TransportOperation operation, EnvelopeWrapDecision decision, ContextBag extensions)
    {
        var (wrapperName, options) = EnvelopeFormat.Parse(decision.Format);
        var wrapper = envelopeWrappers!.Get(wrapperName, rootProvider!);
        var wrapped = wrapper.WrapEnvelope(operation, options, extensions);

        return new TransportOperation(new OutgoingMessage(operation.Message.MessageId, wrapped.Headers, wrapped.Body), operation.AddressTag, operation.Properties, operation.RequiredDispatchConsistency);
    }

    static void LogOutgoingOperations(TransportOperation[] operations)
    {
        var sb = new StringBuilder();

        foreach (var operation in operations)
        {
            if (operation.AddressTag is UnicastAddressTag unicastAddressTag)
            {
                sb.AppendLine($"Destination: {unicastAddressTag.Destination}");
            }

            sb.AppendLine("Message headers:");

            foreach (var kvp in operation.Message.Headers)
            {
                sb.AppendLine($"{kvp.Key} : {kvp.Value}");
            }
        }

        log.Debug(sb.ToString());
    }

    static readonly ILog log = LogManager.GetLogger<RoutingToDispatchConnector>();
    static readonly bool isDebugEnabled = log.IsDebugEnabled;

    public class State
    {
        public bool ImmediateDispatch { get; set; }
    }
}