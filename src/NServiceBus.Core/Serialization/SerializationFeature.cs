#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Linq;
using Features;
using Logging;
using MessageInterfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

        var mainSerializer = CreateMessageSerializer(mainSerializerAndDefinition, mapper, settings);

        var additionalDeserializerDefinitions = context.Settings.GetAdditionalSerializers();
        var additionalDeserializers = new List<IMessageSerializer>();

        var createdSerializers = new Dictionary<object, IMessageSerializer>(ReferenceEqualityComparer.Instance);

        var additionalDeserializerDiagnostics = new List<AdditionalDeserializerDiagnostics>();
        foreach (var definitionAndSettings in additionalDeserializerDefinitions)
        {
            var deserializer = CreateMessageSerializer(definitionAndSettings, mapper, settings);
            additionalDeserializers.Add(deserializer);
            createdSerializers[definitionAndSettings] = deserializer;

            var deserializerType = definitionAndSettings.Item1.GetType();

            additionalDeserializerDiagnostics.Add(new AdditionalDeserializerDiagnostics
            {
                Type = deserializerType.FullName!,
                Version = FileVersionRetriever.GetFileVersion(deserializerType),
                ContentType = deserializer.ContentType,
                SupportsZeroLengthMessages = deserializer.SupportsZeroLengthMessages
            });
        }

        var allowMessageTypeInference = settings.IsMessageTypeInferenceEnabled();
        var resolver = new MessageDeserializerResolver(mainSerializer, additionalDeserializers);
        var logicalMessageFactory = new LogicalMessageFactory(messageMetadataRegistry, mapper);
        context.Pipeline.Register("DeserializeLogicalMessagesConnector", b => new DeserializeMessageConnector(resolver, logicalMessageFactory, messageMetadataRegistry, mapper, allowMessageTypeInference, b.GetRequiredService<PipelineMetrics>()), "Deserializes the physical message body into logical messages");

        var outgoingRegistrations = settings.GetOutgoingSerializers();
        List<OutgoingSerializerDiagnostics>? outgoingSerializerDiagnostics = null;
        if (outgoingRegistrations.Count > 0)
        {
            var outgoingSerializers = outgoingRegistrations.Select(r => (r, createdSerializers[r.DeserializerEntry])).ToList();
            var selector = new OutgoingSerializerSelector(mainSerializerAndDefinition.Item1.GetType(), mainSerializer, outgoingSerializers);
            context.Pipeline.Register("SelectOutgoingSerializer", b => new SelectOutgoingSerializerBehavior(selector, b.GetRequiredService<ILogger<SelectOutgoingSerializerBehavior>>()), "Chooses the serializer for a send or publish by operation, message type, and destination");

            outgoingSerializerDiagnostics = [.. outgoingSerializers.Select(o => new OutgoingSerializerDiagnostics
            {
                Type = o.r.Definition.GetType().FullName!,
                ContentType = o.Item2.ContentType,
                Destinations = o.r.Destinations,
                MessageTypes = [.. o.r.MessageTypes.Select(t => t.FullName!)]
            })];
        }

        var outgoingSerializersConfigured = outgoingRegistrations.Count > 0;
        context.Pipeline.Register("SerializeMessageConnector", b => new SerializeMessageConnector(mainSerializer, messageMetadataRegistry, b.GetRequiredService<PipelineMetrics>(), outgoingSerializersConfigured), "Converts a logical message into a physical message");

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
                ContentType = mainSerializer.ContentType,
                SupportsZeroLengthMessages = mainSerializer.SupportsZeroLengthMessages
            },
            AdditionalDeserializers = additionalDeserializerDiagnostics,
            OutgoingSerializers = outgoingSerializerDiagnostics,
            AllowMessageTypeInference = allowMessageTypeInference
        }, StartupDiagnosticsJsonContext.Default.SerializationDiagnostics);
    }

    static IMessageSerializer CreateMessageSerializer(Tuple<SerializationDefinition, SettingsHolder> definitionAndSettings, IMessageMapper mapper, IReadOnlySettings mainSettings)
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

        return serializer;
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