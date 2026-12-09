#nullable enable

namespace NServiceBus.Serialization;

using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// Interface used for serializing and deserializing messages.
/// </summary>
public interface IMessageSerializer
{
    /// <summary>
    /// Gets the content type into which this serializer serializes the content to.
    /// </summary>
    string ContentType { get; }

    /// <summary>
    /// Gets a value indicating whether the serializer can deserialize a message from an empty body.
    /// Some formats, such as protobuf, serialize a message whose fields all have default values to zero bytes.
    /// When <c>true</c>, an empty body is deserialized like any other body, so a message whose type can't be determined
    /// from the <c>NServiceBus.EnclosedMessageTypes</c> header fails, or is passed to the serializer without message types when type inference is enabled.
    /// When <c>false</c>, a message with an empty body is not passed to the serializer and isn't handled.
    /// </summary>
    bool SupportsZeroLengthMessages => false;

    /// <summary>
    /// Serializes the given set of messages into the given stream.
    /// </summary>
    /// <param name="message">Message to serialize.</param>
    /// <param name="stream">Stream for <paramref name="message" /> to be serialized into.</param>
    void Serialize(object message, Stream stream);

    /// <summary>
    /// Deserializes from the given stream a set of messages.
    /// </summary>
    /// <param name="body">Byte array that contains messages.</param>
    /// <param name="messageTypes">
    /// The list of message types to deserialize. If null the types must be inferred from the
    /// serialized data.
    /// </param>
    /// <returns>Deserialized messages.</returns>
    object[] Deserialize(ReadOnlyMemory<byte> body, IList<Type>? messageTypes = null);
}