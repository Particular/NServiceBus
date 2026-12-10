#nullable enable

namespace NServiceBus.Serialization;

using System;
using Settings;

/// <summary>
/// Configures when an outgoing serializer, added with <c>AddOutgoingSerializer</c>, serializes a send or publish instead of the main serializer.
/// </summary>
/// <typeparam name="T">The serializer definition, for example <see cref="XmlSerializer" />.</typeparam>
public class OutgoingSerializationExtensions<T> : SerializationExtensions<T> where T : SerializationDefinition
{
    internal OutgoingSerializationExtensions(OutgoingSerializerRegistration registration, SettingsHolder endpointConfigurationSettings)
        : base(registration.SerializerSettings, endpointConfigurationSettings) =>
        this.registration = registration;

    /// <summary>
    /// Serializes sends to the given destination with this serializer. The destination is a logical endpoint name or a transport address.
    /// Publishes ignore destination rules.
    /// </summary>
    public OutgoingSerializationExtensions<T> ForDestination(string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        registration.Destinations.Add(destination);
        return this;
    }

    /// <summary>
    /// Serializes sends and publishes of the given message type, and of types derived from it, with this serializer.
    /// A message type rule overrides a destination rule.
    /// </summary>
    public OutgoingSerializationExtensions<T> ForMessageType(Type messageType)
    {
        ArgumentNullException.ThrowIfNull(messageType);
        registration.MessageTypes.Add(messageType);
        return this;
    }

    /// <summary>
    /// Serializes sends and publishes of <typeparamref name="TMessage"/>, and of types derived from it, with this serializer.
    /// A message type rule overrides a destination rule.
    /// </summary>
    public OutgoingSerializationExtensions<T> ForMessageType<TMessage>() => ForMessageType(typeof(TMessage));

    readonly OutgoingSerializerRegistration registration;
}