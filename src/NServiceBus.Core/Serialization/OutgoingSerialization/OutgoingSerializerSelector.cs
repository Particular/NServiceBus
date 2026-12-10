#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Extensibility;
using Microsoft.Extensions.Logging;
using Pipeline;
using Routing;
using Serialization;

sealed partial class OutgoingSerializerSelector
{
    public OutgoingSerializerSelector(Type mainDefinitionType, IMessageSerializer mainSerializer, IReadOnlyList<(OutgoingSerializerRegistration Registration, IMessageSerializer Serializer)> outgoingSerializers)
    {
        foreach (var (registration, serializer) in outgoingSerializers)
        {
            byDefinitionType[registration.Definition.GetType()] = serializer;

            foreach (var destination in registration.Destinations)
            {
                if (!byDestination.TryAdd(destination, serializer))
                {
                    throw new Exception($"The destination '{destination}' has more than one outgoing serializer.");
                }
            }

            foreach (var messageType in registration.MessageTypes)
            {
                messageTypeRules.Add((messageType, serializer));
            }
        }

        byDefinitionType.TryAdd(mainDefinitionType, mainSerializer);
    }

    // Returns null when the main serializer applies, so the connector keeps its current path.
    public IMessageSerializer? Select(IOutgoingLogicalMessageContext context, ILogger logger)
    {
        if (!context.Headers.TryGetValue(Headers.MessageIntent, out var intent))
        {
            return null;
        }

        var isSend = intent == nameof(MessageIntent.Send);
        var isPublish = intent == nameof(MessageIntent.Publish);

        // Replies are out of scope; they are covered by a separate proposal.
        if (!isSend && !isPublish)
        {
            return null;
        }

        if (context.GetOperationProperties().TryGet<OperationState>(out var state))
        {
            return byDefinitionType.TryGetValue(state.DefinitionType, out var chosen)
                ? chosen
                : throw new Exception($"The send or publish options choose the serializer '{state.DefinitionType.FullName}', which the endpoint does not use. Add it with 'EndpointConfiguration.AddOutgoingSerializer<{state.DefinitionType.Name}>()'.");
        }

        var byType = ForMessageType(context.Message.MessageType);
        if (byType != null)
        {
            return byType;
        }

        if (byDestination.Count == 0)
        {
            return null;
        }

        if (isSend)
        {
            foreach (var strategy in context.RoutingStrategies)
            {
                if (strategy is UnicastRoutingStrategy unicast && TryGetByDestination(unicast, out var byDestinationSerializer))
                {
                    return byDestinationSerializer;
                }
            }

            return null;
        }

        WarnAboutIgnoredDestinationRules(context, logger);
        return null;
    }

    bool TryGetByDestination(UnicastRoutingStrategy strategy, out IMessageSerializer serializer)
    {
        if (strategy.Endpoint != null && byDestination.TryGetValue(strategy.Endpoint, out serializer!))
        {
            return true;
        }

        return byDestination.TryGetValue(strategy.Destination, out serializer!);
    }

    IMessageSerializer? ForMessageType(Type messageType) =>
        messageTypeCache.GetOrAdd(messageType, static (type, rules) =>
        {
            foreach (var (ruleType, serializer) in rules)
            {
                if (ruleType.IsAssignableFrom(type))
                {
                    return serializer;
                }
            }

            return null;
        }, messageTypeRules);

    // One serializer per publish: message-driven subscribers share one body, so a destination rule cannot apply to them.
    void WarnAboutIgnoredDestinationRules(IOutgoingLogicalMessageContext context, ILogger logger)
    {
        foreach (var strategy in context.RoutingStrategies)
        {
            if (strategy is not UnicastRoutingStrategy unicast || !TryGetByDestination(unicast, out var serializer))
            {
                continue;
            }

            var key = (context.Message.MessageType, unicast.Destination);
            if (warnedPublishDestinations.TryAdd(key, true))
            {
                LogDestinationRuleIgnoredForPublish(logger, unicast.Destination, context.Message.MessageType.FullName, serializer.ContentType);
            }
        }
    }

    readonly Dictionary<Type, IMessageSerializer> byDefinitionType = [];
    readonly Dictionary<string, IMessageSerializer> byDestination = new(StringComparer.Ordinal);
    readonly List<(Type MessageType, IMessageSerializer Serializer)> messageTypeRules = [];
    readonly ConcurrentDictionary<Type, IMessageSerializer?> messageTypeCache = new();
    readonly ConcurrentDictionary<(Type, string), bool> warnedPublishDestinations = new();

    [LoggerMessage(LogLevel.Warning, "The subscriber '{Subscriber}' of '{EventType}' has a destination rule for the outgoing serializer with content type '{ContentType}'. Destination rules apply only to sends, so the event is published with the serializer chosen for the event. Add a message type rule to choose the serializer of an event.")]
    static partial void LogDestinationRuleIgnoredForPublish(ILogger logger, string subscriber, string? eventType, string contentType);

    public sealed record OperationState(Type DefinitionType);
}