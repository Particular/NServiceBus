#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using NServiceBus.Logging;
using Serialization;
using Settings;

static class SerializationSettingsExtensions
{
    const string AdditionalSerializersSettingsKey = "AdditionalDeserializers";
    const string MainSerializerSettingsKey = "MainSerializer";
    const string OutgoingSerializersSettingsKey = "OutgoingSerializers";
    static readonly ILog log = LogManager.GetLogger(nameof(SerializationSettingsExtensions));

    public static List<Tuple<SerializationDefinition, SettingsHolder>> GetAdditionalSerializers(this SettingsHolder settings)
    {
        if (!settings.TryGet(AdditionalSerializersSettingsKey, out List<Tuple<SerializationDefinition, SettingsHolder>> deserializers))
        {
            deserializers = [];
            settings.Set(AdditionalSerializersSettingsKey, deserializers);
        }
        return deserializers;
    }

    public static List<Tuple<SerializationDefinition, SettingsHolder>> GetAdditionalSerializers(this IReadOnlySettings settings)
    {
        if (settings.TryGet(AdditionalSerializersSettingsKey, out List<Tuple<SerializationDefinition, SettingsHolder>> deserializers))
        {
            return deserializers;
        }
        return [];
    }

    public static List<OutgoingSerializerRegistration> GetOutgoingSerializers(this SettingsHolder settings)
    {
        if (!settings.TryGet(OutgoingSerializersSettingsKey, out List<OutgoingSerializerRegistration> outgoingSerializers))
        {
            outgoingSerializers = [];
            settings.Set(OutgoingSerializersSettingsKey, outgoingSerializers);
        }
        return outgoingSerializers;
    }

    public static List<OutgoingSerializerRegistration> GetOutgoingSerializers(this IReadOnlySettings settings) =>
        settings.TryGet(OutgoingSerializersSettingsKey, out List<OutgoingSerializerRegistration> outgoingSerializers) ? outgoingSerializers : [];

    public static void SetMainSerializer(this SettingsHolder settings, SerializationDefinition definition, SettingsHolder serializerSpecificSettings)
    {
        settings.Set(MainSerializerSettingsKey, Tuple.Create(definition, serializerSpecificSettings));
    }

    public static Tuple<SerializationDefinition, SettingsHolder> GetMainSerializer(this IReadOnlySettings settings)
    {
        if (!settings.TryGet(MainSerializerSettingsKey, out Tuple<SerializationDefinition, SettingsHolder> mainSerializerAndSettings))
        {
            throw new Exception($"A serializer has not been configured. Use 'EndpointConfiguration.{nameof(SerializationConfigExtensions.UseSerialization)}()' to specify a serializer.");
        }

        return mainSerializerAndSettings;
    }
}