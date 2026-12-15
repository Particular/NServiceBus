#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Serialization;

/// <summary>
/// Deserializes the control commands of ServiceControl whichever serializer the endpoint uses. Core owns the content type and the wire format.
/// </summary>
sealed class SagaTimeoutControlSerializer : IMessageSerializer
{
    public string ContentType => SagaTimeoutHeaders.ControlContentType;

    public void Serialize(object message, Stream stream) => throw new NotSupportedException("Control commands are only received by endpoints.");

    public object[] Deserialize(ReadOnlyMemory<byte> body, IList<Type>? messageTypes = null)
    {
        var messageType = messageTypes is { Count: > 0 } ? messageTypes[0] : throw new JsonException("The control command has no message type.");

        object? command = messageType == typeof(RescheduleTimeoutCommandDto)
            ? JsonSerializer.Deserialize(body.Span, SagaTimeoutsJsonContext.Default.RescheduleTimeoutCommandDto)
            : messageType == typeof(CancelTimeoutCommandDto)
                ? JsonSerializer.Deserialize(body.Span, SagaTimeoutsJsonContext.Default.CancelTimeoutCommandDto)
                : throw new JsonException($"'{messageType.FullName}' is not a control command.");

        return [command ?? throw new JsonException("The body of the control command is null.")];
    }
}
