#nullable enable

namespace NServiceBus;

using System;
using Configuration.AdvancedExtensibility;
using Serialization;
using Settings;

/// <summary>
/// Provides configuration options for serialization.
/// </summary>
public static class SerializationConfigExtensions
{
    /// <summary>
    /// Configures the given serializer to be used.
    /// </summary>
    /// <typeparam name="T">The serializer definition eg <see cref="XmlSerializer" />.</typeparam>
    /// <param name="config">The <see cref="EndpointConfiguration" /> instance to apply the settings to.</param>
    public static SerializationExtensions<T> UseSerialization<T>(this EndpointConfiguration config) where T : SerializationDefinition, new()
    {
        ArgumentNullException.ThrowIfNull(config);
        var definition = Activator.CreateInstance<T>();

        return UseSerialization(config, definition);
    }

    /// <summary>
    /// Configures the given serializer to be used.
    /// </summary>
    /// <typeparam name="T">The serializer definition eg <see cref="XmlSerializer" />.</typeparam>
    /// <param name="config">The <see cref="EndpointConfiguration" /> instance to apply the settings to.</param>
    /// <param name="serializationDefinition">An instance of serialization definition.</param>
    public static SerializationExtensions<T> UseSerialization<T>(this EndpointConfiguration config, T serializationDefinition) where T : SerializationDefinition
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(serializationDefinition);

        var settings = new SettingsHolder();
        config.Settings.SetMainSerializer(serializationDefinition, settings);
        return CreateSerializationExtension<T>(settings, config.Settings);
    }

    /// <summary>
    /// Configures additional deserializers to be considered when processing messages. Can be called multiple times.
    /// </summary>
    /// <typeparam name="T">The serializer definition eg <see cref="XmlSerializer" />.</typeparam>
    /// <param name="config">The <see cref="EndpointConfiguration" /> instance to apply the settings to.</param>
    public static SerializationExtensions<T> AddDeserializer<T>(this EndpointConfiguration config) where T : SerializationDefinition, new()
    {
        ArgumentNullException.ThrowIfNull(config);
        var definition = Activator.CreateInstance<T>();

        return AddDeserializer(config, definition);
    }

    /// <summary>
    /// Configures additional deserializers to be considered when processing messages. Can be called multiple times.
    /// </summary>
    /// <typeparam name="T">The serializer definition eg <see cref="XmlSerializer" />.</typeparam>
    /// <param name="config">The <see cref="EndpointConfiguration" /> instance to apply the settings to.</param>
    /// <param name="serializationDefinition">An instance of serialization definition.</param>
    public static SerializationExtensions<T> AddDeserializer<T>(this EndpointConfiguration config, T serializationDefinition) where T : SerializationDefinition
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(serializationDefinition);

        var additionalSerializers = config.GetSettings().GetAdditionalSerializers();

        var settings = new SettingsHolder();
        additionalSerializers.Add(Tuple.Create<SerializationDefinition, SettingsHolder>(serializationDefinition, settings));
        return CreateSerializationExtension<T>(settings, config.Settings);
    }

    /// <summary>
    /// Adds a serializer for outgoing sends and publishes, chosen by destination, by message type, or per operation with <c>UseSerializer</c>.
    /// The serializer is also registered as an additional deserializer. Calling this again for the same <typeparamref name="T"/> returns the same registration.
    /// </summary>
    /// <typeparam name="T">The serializer definition eg <see cref="XmlSerializer" />.</typeparam>
    /// <param name="config">The <see cref="EndpointConfiguration" /> instance to apply the settings to.</param>
    public static OutgoingSerializationExtensions<T> AddOutgoingSerializer<T>(this EndpointConfiguration config) where T : SerializationDefinition, new()
    {
        ArgumentNullException.ThrowIfNull(config);
        var settings = config.GetSettings();

        var outgoingSerializers = settings.GetOutgoingSerializers();
        var registration = outgoingSerializers.Find(r => r.Definition.GetType() == typeof(T));
        if (registration == null)
        {
            var additionalSerializers = settings.GetAdditionalSerializers();
            // Reuse an AddDeserializer<T>() entry so that the endpoint does not register two deserializers with the same content type.
            var deserializerEntry = additionalSerializers.Find(d => d.Item1.GetType() == typeof(T));
            if (deserializerEntry == null)
            {
                deserializerEntry = Tuple.Create<SerializationDefinition, SettingsHolder>(Activator.CreateInstance<T>(), new SettingsHolder());
                additionalSerializers.Add(deserializerEntry);
            }

            registration = new OutgoingSerializerRegistration(deserializerEntry);
            outgoingSerializers.Add(registration);
        }

        return new OutgoingSerializationExtensions<T>(registration, config.Settings);
    }

    static SerializationExtensions<T> CreateSerializationExtension<T>(SettingsHolder serializerSettings, SettingsHolder endpointConfigurationSettings) where T : SerializationDefinition => new SerializationExtensions<T>(serializerSettings, endpointConfigurationSettings);
}