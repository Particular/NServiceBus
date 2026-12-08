#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Linq;
using Features;
using Logging;
using MessageInterfaces;
using Microsoft.Extensions.DependencyInjection;
using Pipeline;
using Serialization;
using Settings;
using Unicast.Messages;

sealed class SerializationFeature : Feature
{

    protected override void Setup(FeatureConfigurationContext context)
    {
        var mapper = context.Settings.Get<IMessageMapper>();
        var settings = context.Settings;
        var messageMetadataRegistry = settings.Get<MessageMetadataRegistry>();
        mapper.Initialize(messageMetadataRegistry.GetAllMessages().Select(m => m.MessageType));

        var mainSerializerAndDefinition = settings.GetMainSerializer();

        var mainDeserializer = CreateMessageDeserializer(mainSerializerAndDefinition, mapper, settings);

        var additionalDeserializerDefinitions = context.Settings.GetAdditionalSerializers();
        var additionalDeserializers = new List<MessageDeserializer>();

        var additionalDeserializerDiagnostics = new List<AdditionalDeserializerDiagnostics>();
        foreach (var definitionAndSettings in additionalDeserializerDefinitions)
        {
            var deserializer = CreateMessageDeserializer(definitionAndSettings, mapper, settings);
            additionalDeserializers.Add(deserializer);

            var deserializerType = definitionAndSettings.Item1.GetType();

            additionalDeserializerDiagnostics.Add(new AdditionalDeserializerDiagnostics
            {
                Type = deserializerType.FullName!,
                Version = FileVersionRetriever.GetFileVersion(deserializerType),
                ContentType = deserializer.Serializer.ContentType,
                SupportsZeroLengthMessages = deserializer.SupportsZeroLengthMessages
            });
        }

        var allowMessageTypeInference = settings.IsMessageTypeInferenceEnabled();
        var resolver = new MessageDeserializerResolver(mainDeserializer, additionalDeserializers);
        var logicalMessageFactory = new LogicalMessageFactory(messageMetadataRegistry, mapper);
        context.Pipeline.Register("DeserializeLogicalMessagesConnector", b => new DeserializeMessageConnector(resolver, logicalMessageFactory, messageMetadataRegistry, mapper, allowMessageTypeInference, b.GetRequiredService<PipelineMetrics>()), "Deserializes the physical message body into logical messages");
        context.Pipeline.Register("SerializeMessageConnector", b => new SerializeMessageConnector(mainDeserializer.Serializer, messageMetadataRegistry, b.GetRequiredService<PipelineMetrics>()), "Converts a logical message into a physical message");

        context.Services.AddSingleton(mapper);
        context.Services.AddSingleton<IMessageCreator>(mapper);
        context.Services.AddSingleton(messageMetadataRegistry);
        context.Services.AddSingleton(logicalMessageFactory);

        LogFoundMessages(messageMetadataRegistry.GetAllMessages());

        context.Settings.AddStartupDiagnosticsSection("Serialization", new SerializationDiagnostics
        {
            MainSerializer = new MainSerializerDiagnostics
            {
                Type = mainSerializerAndDefinition.Item1.GetType().FullName!,
                Version = FileVersionRetriever.GetFileVersion(mainSerializerAndDefinition.Item1.GetType()),
                ContentType = mainDeserializer.Serializer.ContentType,
                SupportsZeroLengthMessages = mainDeserializer.SupportsZeroLengthMessages
            },
            AdditionalDeserializers = additionalDeserializerDiagnostics,
            AllowMessageTypeInference = allowMessageTypeInference
        }, StartupDiagnosticsJsonContext.Default.SerializationDiagnostics);
    }

    static MessageDeserializer CreateMessageDeserializer(Tuple<SerializationDefinition, SettingsHolder> definitionAndSettings, IMessageMapper mapper, IReadOnlySettings mainSettings)
    {
        var definition = definitionAndSettings.Item1;
        var deserializerSettings = definitionAndSettings.Item2;
        deserializerSettings.Merge(mainSettings);
        deserializerSettings.PreventChanges();

        var serializerFactory = definition.Configure(deserializerSettings);
        var serializer = serializerFactory(mapper);

        if (string.IsNullOrWhiteSpace(serializer.ContentType))
        {
            throw new ArgumentException($"Serializer '{definition.GetType().Name}' defines no content type. Ensure the '{nameof(serializer.ContentType)}' property of the serializer has a value.");
        }

        return new MessageDeserializer(serializer, definition.SupportsZeroLengthMessages);
    }

    static void LogFoundMessages(MessageMetadata[] messageDefinitions)
    {
        if (!Logger.IsInfoEnabled)
        {
            return;
        }
        Logger.DebugFormat("Number of messages found: {0}", messageDefinitions.Length);
        if (!Logger.IsDebugEnabled)
        {
            return;
        }
        Logger.Debug($"Message definitions: {Environment.NewLine}{string.Join(Environment.NewLine, messageDefinitions.Select(md => md.MessageType.FullName))}");
    }

    static readonly ILog Logger = LogManager.GetLogger<SerializationFeature>();
}