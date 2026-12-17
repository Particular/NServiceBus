#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.IO;
using Serialization;

/// <summary>
/// Serializes and deserializes timeout payloads with the endpoint's serializers, without exposing them as container services.
/// </summary>
sealed class SagaTimeoutSerializer(IMessageSerializer mainSerializer, MessageDeserializerResolver deserializerResolver)
{
    public string ContentType => mainSerializer.ContentType;

    public ReadOnlyMemory<byte> Serialize(object message)
    {
        using var stream = new MemoryStream();
        mainSerializer.Serialize(message, stream);
        return stream.ToArray();
    }

    public object Deserialize(ReadOnlyMemory<byte> payload, string contentType, Type messageType)
    {
        var deserializer = deserializerResolver.Resolve(new Dictionary<string, string> { [Headers.ContentType] = contentType });
        var messages = deserializer.Deserialize(payload, [messageType]);
        return messages.Length == 1
            ? messages[0]
            : throw new InvalidOperationException($"Expected one message of type '{messageType.FullName}' in the timeout payload but found {messages.Length}.");
    }
}
