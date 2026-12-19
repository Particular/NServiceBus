#nullable enable

namespace NServiceBus.Serialization;

using System;

/// <summary>
/// Chooses the serializer for outgoing sends and publishes by content type. The content type can name the main serializer, an additional deserializer, or an outgoing serializer.
/// </summary>
public class OutgoingSerializationRules
{
    internal OutgoingSerializationRules(OutgoingSerializationConfiguration configuration) => this.configuration = configuration;

    /// <summary>
    /// Serializes sends to the given destination with the serializer that has <paramref name="contentType"/>. The destination is a logical endpoint name or a transport address.
    /// A destination rule overrides a message type rule. Publishes and replies ignore destination rules.
    /// </summary>
    public OutgoingSerializationRules ForDestination(string destination, string contentType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        configuration.DestinationRules.Add(new DestinationRule(destination, new SerializerReference(contentType, null)));
        return this;
    }

    /// <summary>
    /// Serializes sends and publishes of the given message type, and of types derived from it, with the serializer that has <paramref name="contentType"/>.
    /// Among matching message type rules, the rule for the most derived type applies.
    /// </summary>
    public OutgoingSerializationRules ForMessageType(Type messageType, string contentType)
    {
        ArgumentNullException.ThrowIfNull(messageType);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        configuration.MessageTypeRules.Add(new MessageTypeRule(messageType, new SerializerReference(contentType, null)));
        return this;
    }

    /// <summary>
    /// Serializes sends and publishes of <typeparamref name="TMessage"/>, and of types derived from it, with the serializer that has <paramref name="contentType"/>.
    /// Among matching message type rules, the rule for the most derived type applies.
    /// </summary>
    public OutgoingSerializationRules ForMessageType<TMessage>(string contentType) => ForMessageType(typeof(TMessage), contentType);

    readonly OutgoingSerializationConfiguration configuration;
}