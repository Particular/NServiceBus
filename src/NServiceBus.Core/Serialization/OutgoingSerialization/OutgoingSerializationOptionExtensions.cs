#nullable enable

namespace NServiceBus;

using System;
using Extensibility;
using Serialization;

/// <summary>
/// Chooses the serializer for one send or publish.
/// </summary>
public static class OutgoingSerializationOptionExtensions
{
    /// <summary>
    /// Serializes this send with <typeparamref name="T"/>, overriding destination and message type rules.
    /// <typeparamref name="T"/> must be the main serializer or added with <c>AddOutgoingSerializer</c>.
    /// </summary>
    public static void UseSerializer<T>(this SendOptions options) where T : SerializationDefinition
    {
        ArgumentNullException.ThrowIfNull(options);
        options.GetExtensions().Set(new OutgoingSerializerSelector.OperationState(typeof(T)));
    }

    /// <summary>
    /// Serializes this publish with <typeparamref name="T"/>, overriding message type rules.
    /// <typeparamref name="T"/> must be the main serializer or added with <c>AddOutgoingSerializer</c>.
    /// </summary>
    public static void UseSerializer<T>(this PublishOptions options) where T : SerializationDefinition
    {
        ArgumentNullException.ThrowIfNull(options);
        options.GetExtensions().Set(new OutgoingSerializerSelector.OperationState(typeof(T)));
    }
}