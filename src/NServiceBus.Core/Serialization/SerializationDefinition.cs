#nullable enable

namespace NServiceBus.Serialization;

using System;
using MessageInterfaces;
using Settings;

/// <summary>
/// Implemented by serializers to provide their capabilities.
/// </summary>
public abstract class SerializationDefinition
{
    /// <summary>
    /// Provides a factory method for building a message serializer.
    /// </summary>
    public abstract Func<IMessageMapper, IMessageSerializer> Configure(IReadOnlySettings settings);

    /// <summary>
    /// Gets a value indicating whether the serializer can deserialize a message from an empty body.
    /// Some formats, such as protobuf, serialize a message whose fields all have default values to zero bytes.
    /// When <c>false</c>, a message with an empty body is not passed to the serializer and isn't handled.
    /// </summary>
    public virtual bool SupportsZeroLengthMessages => false;
}