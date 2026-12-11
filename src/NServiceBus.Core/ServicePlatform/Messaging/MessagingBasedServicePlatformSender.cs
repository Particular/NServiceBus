#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using NServiceBus.Pipeline;
using NServiceBus.Routing;
using NServiceBus.ServicePlatform;
using NServiceBus.Transport;

class MessagingBasedServicePlatformSender<TMessage> : ServicePlatformSender<TMessage>
{
    readonly Dictionary<string, string> headers;
    readonly JsonTypeInfo<TMessage> jsonTypeInfo;
    readonly IMessageDispatcher messageDispatcher;
    readonly UnicastAddressTag destinationAddress;

    public MessagingBasedServicePlatformSender(JsonTypeInfo<TMessage> jsonTypeInfo, IMessageDispatcher messageDispatcher, UnicastAddressTag destinationAddress, string? replyToAddress)
    {
        this.jsonTypeInfo = jsonTypeInfo;
        this.messageDispatcher = messageDispatcher;
        this.destinationAddress = destinationAddress;

        headers = new()
        {
            [Headers.EnclosedMessageTypes] = typeof(TMessage).FullName!,
            [Headers.ContentType] = ContentTypes.Json,
            [Headers.MessageIntent] = MessageIntent.Send.ToString()
        };

        if (replyToAddress is not null)
        {
            headers[Headers.ReplyToAddress] = replyToAddress;
        }
    }

    public override async Task Send(TMessage message, CancellationToken cancellationToken = default)
    {
        using var bufferWriter = new ArrayPoolBufferWriter<byte>();
        var writer = new Utf8JsonWriter(bufferWriter);
        await using var _ = writer.ConfigureAwait(false);
        JsonSerializer.Serialize(writer, message, jsonTypeInfo);

        var outgoingMessage = new OutgoingMessage(
            Guid.NewGuid().ToString(),
            headers,
            bufferWriter.WrittenMemory
        );

        var transportOperation = new TransportOperation(outgoingMessage, destinationAddress);
        await messageDispatcher.Dispatch(new(transportOperation), new(), cancellationToken).ConfigureAwait(false);
    }

    internal override async Task Send(TMessage message, string enclosedMessageType, IReadOnlyDictionary<string, string> additionalHeaders, CancellationToken cancellationToken = default)
    {
        var transportOperation = CreateOperation(message, enclosedMessageType, additionalHeaders);
        await messageDispatcher.Dispatch(new(transportOperation), new(), cancellationToken).ConfigureAwait(false);
    }

    internal override Task Send(TMessage message, string enclosedMessageType, IReadOnlyDictionary<string, string> additionalHeaders, IBehaviorContext context)
    {
        var transportOperation = CreateOperation(message, enclosedMessageType, additionalHeaders);
        if (context.Extensions.TryGet<PendingTransportOperations>(out var pendingOperations))
        {
            pendingOperations.Add(transportOperation);
            return Task.CompletedTask;
        }

        return messageDispatcher.Dispatch(new(transportOperation), new(), context.CancellationToken);
    }

    TransportOperation CreateOperation(TMessage message, string enclosedMessageType, IReadOnlyDictionary<string, string> additionalHeaders)
    {
        // The body is copied because the operation can outlive the pooled buffer when it is added to the pending operations of a message.
        var body = JsonSerializer.SerializeToUtf8Bytes(message, jsonTypeInfo);
        var operationHeaders = new Dictionary<string, string>(headers) { [Headers.EnclosedMessageTypes] = enclosedMessageType };
        foreach (var (key, value) in additionalHeaders)
        {
            operationHeaders[key] = value;
        }

        return new TransportOperation(new OutgoingMessage(Guid.NewGuid().ToString(), operationHeaders, body), destinationAddress);
    }
}
