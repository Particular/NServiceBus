namespace NServiceBus;

using System;
using System.Collections.Generic;

class MessageDeserializerResolver
{
    public MessageDeserializerResolver(MessageDeserializer mainDeserializer, IEnumerable<MessageDeserializer> additionalDeserializers)
    {
        this.mainDeserializer = mainDeserializer;

        foreach (var additionalDeserializer in additionalDeserializers)
        {
            var contentType = additionalDeserializer.Serializer.ContentType;

            if (deserializersMap.ContainsKey(contentType))
            {
                throw new Exception($"Multiple deserializers are registered for content-type '{contentType}'. Remove ambiguous deserializers.");
            }

            deserializersMap.Add(contentType, additionalDeserializer);
        }
    }

    public MessageDeserializer Resolve(Dictionary<string, string> headers)
    {
        if (headers.TryGetValue(Headers.ContentType, out var contentType))
        {
            if (contentType != null && deserializersMap.TryGetValue(contentType, out var deserializer))
            {
                return deserializer;
            }
        }

        return mainDeserializer;
    }

    readonly MessageDeserializer mainDeserializer;
    readonly Dictionary<string, MessageDeserializer> deserializersMap = [];
}