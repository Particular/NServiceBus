#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using Serialization;
using Settings;

sealed class OutgoingSerializerRegistration(Tuple<SerializationDefinition, SettingsHolder> deserializerEntry)
{
    // The same entry is in the additional deserializers, so the endpoint creates one instance that both serializes and deserializes.
    public Tuple<SerializationDefinition, SettingsHolder> DeserializerEntry { get; } = deserializerEntry;

    public SerializationDefinition Definition => DeserializerEntry.Item1;

    // Set when the endpoint starts and creates the serializer.
    public IMessageSerializer? Serializer { get; set; }
}

// A rule names its serializer by content type, or by the registration it was added on, which Core resolves to a content type at startup.
sealed record SerializerReference(string? ContentType, OutgoingSerializerRegistration? Registration)
{
    public string ResolveContentType() => ContentType ?? Registration!.Serializer!.ContentType;
}

sealed record DestinationRule(string Destination, SerializerReference Serializer);

sealed record MessageTypeRule(Type MessageType, SerializerReference Serializer);

sealed class OutgoingSerializationConfiguration
{
    public List<OutgoingSerializerRegistration> Registrations { get; } = [];

    public List<DestinationRule> DestinationRules { get; } = [];

    public List<MessageTypeRule> MessageTypeRules { get; } = [];

    // Envelope formats, as written by EnvelopeFormat.Create. Null when no wrap is configured by default.
    public string? DefaultWrap { get; set; }

    public List<(string Destination, string Format)> WrapDestinationRules { get; } = [];

    public List<(Type MessageType, string Format)> WrapMessageTypeRules { get; } = [];

    public bool IsConfigured => Registrations.Count > 0 || DestinationRules.Count > 0 || MessageTypeRules.Count > 0
        || DefaultWrap != null || WrapDestinationRules.Count > 0 || WrapMessageTypeRules.Count > 0;
}