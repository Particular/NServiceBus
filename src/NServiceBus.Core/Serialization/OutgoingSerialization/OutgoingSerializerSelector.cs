#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Extensibility;
using Microsoft.Extensions.Logging;
using Pipeline;
using Routing;
using Serialization;

sealed partial class OutgoingSerializerSelector
{
    // Validates the configuration; an exception fails endpoint startup.
    public OutgoingSerializerSelector(
        IMessageSerializer mainSerializer,
        IReadOnlyList<IMessageSerializer> additionalDeserializers,
        OutgoingSerializationConfiguration configuration,
        IEnumerable<Type> registeredMessageTypes)
    {
        this.mainSerializer = mainSerializer;
        rulesConfigured = configuration.IsConfigured;

        var outgoingContentTypes = new HashSet<string>(StringComparer.Ordinal);
        var outgoingSerializers = new HashSet<IMessageSerializer>(ReferenceEqualityComparer.Instance);
        foreach (var registration in configuration.Registrations)
        {
            var serializer = registration.Serializer!;
            if (serializer.ContentType == mainSerializer.ContentType)
            {
                throw new Exception($"The outgoing serializer '{registration.Definition.GetType().FullName}' has the content type '{serializer.ContentType}' of the main serializer. To choose the main serializer, name its content type in a rule instead of adding it as an outgoing serializer.");
            }

            if (!outgoingContentTypes.Add(serializer.ContentType))
            {
                throw new Exception($"Two outgoing serializers have the content type '{serializer.ContentType}'. Give each outgoing serializer its own content type.");
            }

            outgoingSerializers.Add(serializer);
        }

        // Checked here, before the deserializer resolver reports the same conflict without naming AddOutgoingSerializer.
        foreach (var registration in configuration.Registrations)
        {
            var contentType = registration.Serializer!.ContentType;
            if (additionalDeserializers.Any(d => !outgoingSerializers.Contains(d) && d.ContentType == contentType))
            {
                throw new Exception($"The outgoing serializer '{registration.Definition.GetType().FullName}' has the content type '{contentType}' of an additional deserializer. AddOutgoingSerializer also adds a deserializer, so the endpoint would have two deserializers for '{contentType}'. To send with the additional deserializer, name '{contentType}' in a rule or with UseSerializer instead of adding an outgoing serializer.");
            }
        }

        // The main serializer wins over an additional deserializer with the same content type, which AddDeserializer allows.
        byContentType[mainSerializer.ContentType] = mainSerializer;
        foreach (var deserializer in additionalDeserializers)
        {
            byContentType.TryAdd(deserializer.ContentType, deserializer);
        }

        IMessageSerializer Resolve(SerializerReference reference, string rule)
        {
            var contentType = reference.ResolveContentType();
            return byContentType.TryGetValue(contentType, out var serializer)
                ? serializer
                : throw new Exception($"The {rule} names the content type '{contentType}', which no serializer of this endpoint has. Use the content type of the main serializer, an additional deserializer, or an outgoing serializer.");
        }

        foreach (var rule in configuration.DestinationRules)
        {
            if (!byDestination.TryAdd(rule.Destination, Resolve(rule.Serializer, $"rule for destination '{rule.Destination}'")))
            {
                throw new Exception($"The destination '{rule.Destination}' has more than one outgoing serializer rule.");
            }
        }

        foreach (var rule in configuration.MessageTypeRules)
        {
            if (messageTypeRules.Any(r => r.MessageType == rule.MessageType))
            {
                throw new Exception($"The message type '{rule.MessageType.FullName}' has more than one outgoing serializer rule.");
            }

            messageTypeRules.Add((rule.MessageType, Resolve(rule.Serializer, $"rule for message type '{rule.MessageType.FullName}'")));
        }

        // Ambiguous rules can be detected only for message types that the endpoint knows; other types fail on their first send or publish.
        foreach (var messageType in registeredMessageTypes)
        {
            _ = ForMessageType(messageType);
        }
    }

    public IMessageSerializer Select(IOutgoingLogicalMessageContext context, ILogger logger)
    {
        var operationProperties = context.GetOperationProperties();

        // Only SendOptions, PublishOptions, and ReplyOptions set the option, so it needs no intent check.
        if (operationProperties.TryGet<OperationState>(out var state))
        {
            return byContentType.TryGetValue(state.ContentType, out var chosen)
                ? chosen
                : throw new Exception($"The options choose the serializer with content type '{state.ContentType}', which no serializer of this endpoint has. Use the content type of the main serializer, an additional deserializer, or an outgoing serializer.");
        }

        if (!rulesConfigured)
        {
            return mainSerializer;
        }

        context.Headers.TryGetValue(Headers.MessageIntent, out var intent);

        var isSend = intent == nameof(MessageIntent.Send);
        var isPublish = intent == nameof(MessageIntent.Publish);
        var isReply = intent == nameof(MessageIntent.Reply);

        if (!isSend && !isPublish && !isReply)
        {
            return mainSerializer;
        }

        if (operationProperties.TryGet<KeepMainSerializer>(out _))
        {
            return mainSerializer;
        }

        if (isReply)
        {
            // The deserializer resolver has already set the header to the content type of the serializer it used.
            if (context.TryGetIncomingPhysicalMessage(out var incoming)
                && incoming.Headers.TryGetValue(Headers.ContentType, out var incomingContentType)
                && incomingContentType != null
                && byContentType.TryGetValue(incomingContentType, out var incomingSerializer))
            {
                return incomingSerializer;
            }

            return mainSerializer;
        }

        if (isSend && byDestination.Count > 0)
        {
            foreach (var strategy in context.RoutingStrategies)
            {
                if (strategy is UnicastRoutingStrategy unicast && TryGetByDestination(unicast, out var byDestinationSerializer))
                {
                    return byDestinationSerializer;
                }
            }
        }

        if (isPublish && byDestination.Count > 0)
        {
            WarnAboutIgnoredDestinationRules(context, logger);
        }

        return ForMessageType(context.Message.MessageType) ?? mainSerializer;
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
        messageTypeRules.Count == 0 ? null : messageTypeCache.GetOrAdd(messageType, static (type, rules) =>
        {
            var matches = rules.Where(r => r.MessageType.IsAssignableFrom(type)).ToList();

            // The most derived rules are those that no other matching rule derives from.
            var mostDerived = matches.Where(m => !matches.Any(o => o.MessageType != m.MessageType && m.MessageType.IsAssignableFrom(o.MessageType))).ToList();

            return mostDerived.Count switch
            {
                0 => null,
                1 => mostDerived[0].Serializer,
                _ => throw new Exception($"The outgoing serializer rules for '{mostDerived[0].MessageType.FullName}' and '{mostDerived[1].MessageType.FullName}' both match '{type.FullName}', and neither type derives from the other. Add a rule for '{type.FullName}' or remove one of them.")
            };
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

            if (warnedPublishDestinations.TryAdd((context.Message.MessageType, unicast.Destination), true))
            {
                LogDestinationRuleIgnoredForPublish(logger, unicast.Destination, context.Message.MessageType.FullName, serializer.ContentType);
            }
        }
    }

    [LoggerMessage(LogLevel.Warning, "The subscriber '{Subscriber}' of '{EventType}' has a destination rule for the serializer with content type '{ContentType}'. Destination rules apply only to sends, so the event is published with the serializer chosen for the event. Add a message type rule to choose the serializer of an event.")]
    static partial void LogDestinationRuleIgnoredForPublish(ILogger logger, string subscriber, string? eventType, string contentType);

    readonly IMessageSerializer mainSerializer;
    // False when the endpoint configures no outgoing serializer and no rule; then only UseSerializer options change the serializer.
    readonly bool rulesConfigured;
    readonly Dictionary<string, IMessageSerializer> byContentType = new(StringComparer.Ordinal);
    readonly Dictionary<string, IMessageSerializer> byDestination = new(StringComparer.Ordinal);
    readonly List<(Type MessageType, IMessageSerializer Serializer)> messageTypeRules = [];
    readonly ConcurrentDictionary<Type, IMessageSerializer?> messageTypeCache = new();
    readonly ConcurrentDictionary<(Type, string), bool> warnedPublishDestinations = new();

    public sealed record OperationState(string ContentType);

    // Set by ReplyToOriginator, which runs while a later message is handled, so the incoming serializer is not the originator's.
    public sealed record KeepMainSerializer;
}