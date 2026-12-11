#nullable enable

namespace NServiceBus.Serialization;

using System;
using Settings;

/// <summary>
/// Configures an outgoing serializer added with <c>AddOutgoingSerializer</c>. The rules added here name this serializer by its content type, which Core reads when the endpoint starts.
/// </summary>
/// <typeparam name="T">The serializer definition, for example <see cref="XmlSerializer" />.</typeparam>
public class OutgoingSerializationExtensions<T> : SerializationExtensions<T> where T : SerializationDefinition
{
    internal OutgoingSerializationExtensions(OutgoingSerializerRegistration registration, OutgoingSerializationConfiguration configuration, SettingsHolder endpointConfigurationSettings)
        : base(registration.DeserializerEntry.Item2, endpointConfigurationSettings)
    {
        this.registration = registration;
        this.configuration = configuration;
    }

    /// <summary>
    /// Serializes sends to the given destination with this serializer. The destination is a logical endpoint name or a transport address.
    /// A destination rule overrides a message type rule. Publishes and replies ignore destination rules.
    /// </summary>
    public OutgoingSerializationExtensions<T> ForDestination(string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        configuration.DestinationRules.Add(new DestinationRule(destination, new SerializerReference(null, registration)));
        return this;
    }

    /// <summary>
    /// Serializes sends and publishes of the given message type, and of types derived from it, with this serializer.
    /// Among matching message type rules, the rule for the most derived type applies.
    /// </summary>
    public OutgoingSerializationExtensions<T> ForMessageType(Type messageType)
    {
        ArgumentNullException.ThrowIfNull(messageType);
        configuration.MessageTypeRules.Add(new MessageTypeRule(messageType, new SerializerReference(null, registration)));
        return this;
    }

    /// <summary>
    /// Serializes sends and publishes of <typeparamref name="TMessage"/>, and of types derived from it, with this serializer.
    /// Among matching message type rules, the rule for the most derived type applies.
    /// </summary>
    public OutgoingSerializationExtensions<T> ForMessageType<TMessage>() => ForMessageType(typeof(TMessage));

    readonly OutgoingSerializerRegistration registration;
    readonly OutgoingSerializationConfiguration configuration;
}