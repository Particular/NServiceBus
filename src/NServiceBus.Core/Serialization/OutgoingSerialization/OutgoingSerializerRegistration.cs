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

    public SettingsHolder SerializerSettings => DeserializerEntry.Item2;

    public List<string> Destinations { get; } = [];

    public List<Type> MessageTypes { get; } = [];
}