#nullable enable

namespace NServiceBus;

using System;
using Extensibility;

/// <summary>
/// Chooses the serializer for one send, publish, or reply.
/// </summary>
public static class OutgoingSerializationOptionExtensions
{
    /// <summary>
    /// Serializes this send with the serializer that has <paramref name="contentType"/>, overriding destination and message type rules.
    /// </summary>
    public static void UseSerializer(this SendOptions options, string contentType) => Set(options, contentType);

    /// <summary>
    /// Serializes this publish with the serializer that has <paramref name="contentType"/>, overriding message type rules.
    /// </summary>
    public static void UseSerializer(this PublishOptions options, string contentType) => Set(options, contentType);

    /// <summary>
    /// Serializes this reply with the serializer that has <paramref name="contentType"/>, overriding the serializer of the incoming message.
    /// </summary>
    public static void UseSerializer(this ReplyOptions options, string contentType) => Set(options, contentType);

    static void Set(ExtendableOptions options, string contentType)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        options.GetExtensions().Set(new OutgoingSerializerSelector.OperationState(contentType));
    }
}