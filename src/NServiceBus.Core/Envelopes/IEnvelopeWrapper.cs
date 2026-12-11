#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using Extensibility;
using Transport;

/// <summary>
/// Wraps an outgoing message in an envelope format, such as a CloudEvent.
/// </summary>
public interface IEnvelopeWrapper
{
    /// <summary>
    /// Returns the headers and body that the transport sends for the operation.
    /// </summary>
    /// <param name="operation">The operation with the serialized message, its address tag, and its dispatch properties.</param>
    /// <param name="options">The options of the wrap decision, without the wrapper name.</param>
    /// <param name="extensions">The <c>ContextBag</c> of the routing context.</param>
    WrappedEnvelope WrapEnvelope(TransportOperation operation, string options, ContextBag extensions);
}

/// <summary>
/// The headers and body of a message wrapped in an envelope format.
/// </summary>
/// <param name="Headers">The headers that the transport sends. Return a new dictionary for each call.</param>
/// <param name="Body">The body that the transport sends. Return a new buffer for each call.</param>
public readonly record struct WrappedEnvelope(Dictionary<string, string> Headers, ReadOnlyMemory<byte> Body);