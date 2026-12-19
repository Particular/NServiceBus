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
    /// Adds a serializer for outgoing sends and publishes, chosen by the rules added on the returned object, by <see cref="OutgoingSerialization"/> rules, or per operation with <c>UseSerializer</c>.
    /// The serializer is also registered as an additional deserializer. Its content type must differ from the main serializer, from every additional deserializer, and from every other outgoing serializer.
    /// Configuring an outgoing serializer or a rule makes replies use the serializer of the incoming message.
    /// </summary>
    /// <typeparam name="T">The serializer definition eg <see cref="XmlSerializer" />.</typeparam>
    /// <param name="config">The <see cref="EndpointConfiguration" /> instance to apply the settings to.</param>
    public static OutgoingSerializationExtensions<T> AddOutgoingSerializer<T>(this EndpointConfiguration config) where T : SerializationDefinition, new()
    {
        ArgumentNullException.ThrowIfNull(config);
        var settings = config.GetSettings();

        var deserializerEntry = Tuple.Create<SerializationDefinition, SettingsHolder>(Activator.CreateInstance<T>(), new SettingsHolder());
        settings.GetAdditionalSerializers().Add(deserializerEntry);

        var configuration = settings.GetOutgoingSerialization();
        var registration = new OutgoingSerializerRegistration(deserializerEntry);
        configuration.Registrations.Add(registration);

        return new OutgoingSerializationExtensions<T>(registration, configuration, config.Settings);
    }

    /// <summary>
    /// Adds rules that choose the serializer for outgoing sends and publishes by content type, including the main serializer and additional deserializers.
    /// Configuring a rule makes replies use the serializer of the incoming message.
    /// </summary>
    /// <param name="config">The <see cref="EndpointConfiguration" /> instance to apply the settings to.</param>
    public static OutgoingSerializationRules OutgoingSerialization(this EndpointConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new OutgoingSerializationRules(config.GetSettings().GetOutgoingSerialization());
    }

    static SerializationExtensions<T> CreateSerializationExtension<T>(SettingsHolder serializerSettings, SettingsHolder endpointConfigurationSettings) where T : SerializationDefinition => new SerializationExtensions<T>(serializerSettings, endpointConfigurationSettings);
}