#nullable enable

namespace NServiceBus.Sagas;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

/// <summary>
/// A saga timeout as stored by a persister that supports timeout management.
/// </summary>
/// <param name="TimeoutId">Stable identity of the timeout for its whole lifetime. Opaque to persisters.</param>
/// <param name="SagaId">The saga that owns the timeout.</param>
/// <param name="SagaDataType">The saga data type of the owning saga.</param>
/// <param name="MessageId">Identifies the timeout message that is allowed to fire the timeout. Replaced on every reschedule.</param>
/// <param name="Version">Starts at 1 and increases by one on every reschedule.</param>
/// <param name="TypeName">The full name of the timeout message type.</param>
/// <param name="DueAt">The last requested due time.</param>
/// <param name="ContentType">The content type of <paramref name="Payload"/>.</param>
/// <param name="Payload">The serialized timeout message. Persisters must store and return these bytes unchanged.</param>
/// <param name="Headers">The outgoing headers of the timeout message, reused when the timeout is rescheduled.</param>
[Experimental("NSBEXP0001")]
public sealed record SagaTimeoutRecord(
    string TimeoutId,
    Guid SagaId,
    Type SagaDataType,
    string MessageId,
    long Version,
    string TypeName,
    DateTimeOffset DueAt,
    string ContentType,
    ReadOnlyMemory<byte> Payload,
    IReadOnlyDictionary<string, string> Headers);
