#nullable enable

namespace NServiceBus;

using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Logging;
using Microsoft.Extensions.Logging;
using Pipeline;
using Serialization;
using Unicast.Messages;

class SerializeMessageConnector : StageConnector<IOutgoingLogicalMessageContext, IOutgoingPhysicalMessageContext>
{
    public SerializeMessageConnector(IMessageSerializer messageSerializer, MessageMetadataRegistry messageMetadataRegistry, PipelineMetrics pipelineMetrics, OutgoingSerializerSelector? outgoingSerializerSelector = null, ILogger? logger = null)
    {
        this.messageSerializer = messageSerializer;
        this.outgoingSerializerSelector = outgoingSerializerSelector;
        this.logger = logger;
        this.messageMetadataRegistry = messageMetadataRegistry;
        this.pipelineMetrics = pipelineMetrics;
    }

    public override async Task Invoke(IOutgoingLogicalMessageContext context, Func<IOutgoingPhysicalMessageContext, Task> stage)
    {
        if (log.IsDebugEnabled)
        {
            log.DebugFormat("Serializing message '{0}' with id '{1}', ToString() of the message yields: {2}",
                context.Message.MessageType != null ? context.Message.MessageType.AssemblyQualifiedName : "unknown",
                context.MessageId, context.Message.Instance);
        }

        if (context.ShouldSkipSerialization())
        {
            await stage(this.CreateOutgoingPhysicalMessageContext(ReadOnlyMemory<byte>.Empty, context.RoutingStrategies, context)).ConfigureAwait(false);
            return;
        }

        // Choosing here uses the message type that is serialized, after mutators and behaviors in the logical stage changed it.
        var serializer = outgoingSerializerSelector == null ? messageSerializer : outgoingSerializerSelector.Select(context, logger!);
        var wrapFormat = outgoingSerializerSelector?.SelectWrap(context);

        context.Headers[Headers.ContentType] = serializer.ContentType;
        var metadata = messageMetadataRegistry.GetMessageMetadata(context.Message.MessageType);
        context.Headers[Headers.EnclosedMessageTypes] = metadata.MessageHierarchySerialized;

        using (var ms = new MemoryStream())
        {
            var serializeStart = Stopwatch.GetTimestamp();
            try
            {
                serializer.Serialize(context.Message.Instance, ms);
                pipelineMetrics.RecordSerializeTime(context, Stopwatch.GetElapsedTime(serializeStart), context.Message.MessageType?.FullName);
            }
#pragma warning disable PS0019
            catch (Exception ex)
#pragma warning restore PS0019
            {
                pipelineMetrics.RecordSerializeTime(context, Stopwatch.GetElapsedTime(serializeStart), context.Message.MessageType?.FullName, error: ex);
                throw;
            }

            var body = ms.GetBuffer().AsMemory(0, (int)ms.Position);

            var physicalContext = this.CreateOutgoingPhysicalMessageContext(body, context.RoutingStrategies, context);
            if (wrapFormat != null)
            {
                physicalContext.Extensions.Set(EnvelopeWrapDecision.ContextBagKey, new EnvelopeWrapDecision(context.MessageId, wrapFormat));
            }

            await stage(physicalContext).ConfigureAwait(false);
        }
    }

    readonly MessageMetadataRegistry messageMetadataRegistry;
    readonly IMessageSerializer messageSerializer;
    readonly PipelineMetrics pipelineMetrics;
    readonly OutgoingSerializerSelector? outgoingSerializerSelector;
    readonly ILogger? logger;

    static readonly ILog log = LogManager.GetLogger<SerializeMessageConnector>();
}