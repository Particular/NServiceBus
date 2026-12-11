#nullable enable

namespace NServiceBus;

using System;
using Extensibility;

/// <summary>
/// Chooses the serializer for one send, publish, or reply. The content type can name the main serializer, an additional deserializer, or an outgoing serializer.
/// The option applies whether or not the endpoint configures outgoing serializers or rules. The operation fails when no serializer of the endpoint has the content type.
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

    /// <summary>
    /// Wraps this send in the envelope format of <typeparamref name="TWrapper"/>, overriding destination and message type rules.
    /// </summary>
    public static void UseEnvelopeWrapper<TWrapper>(this SendOptions options, string wrapperOptions = "") where TWrapper : IEnvelopeWrapper => SetWrap(options, EnvelopeFormat.Create<TWrapper>(wrapperOptions));

    /// <summary>
    /// Wraps this publish in the envelope format of <typeparamref name="TWrapper"/>, overriding message type rules.
    /// </summary>
    public static void UseEnvelopeWrapper<TWrapper>(this PublishOptions options, string wrapperOptions = "") where TWrapper : IEnvelopeWrapper => SetWrap(options, EnvelopeFormat.Create<TWrapper>(wrapperOptions));

    /// <summary>
    /// Wraps this reply in the envelope format of <typeparamref name="TWrapper"/>, overriding the format of the incoming message.
    /// </summary>
    public static void UseEnvelopeWrapper<TWrapper>(this ReplyOptions options, string wrapperOptions = "") where TWrapper : IEnvelopeWrapper => SetWrap(options, EnvelopeFormat.Create<TWrapper>(wrapperOptions));

    static void SetWrap(ExtendableOptions options, string format)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.GetExtensions().Set(new OutgoingSerializerSelector.OperationWrap(format));
    }

    static void Set(ExtendableOptions options, string contentType)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        options.GetExtensions().Set(new OutgoingSerializerSelector.OperationState(contentType));
    }
}