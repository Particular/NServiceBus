#nullable enable

namespace NServiceBus.ServicePlatform;

using System;
using System.Collections.Generic;
using System.Threading;
using Pipeline;
using System.Threading.Tasks;

/// <summary>
/// Abstraction for sending messages to the Particular Service Platform.
/// </summary>
/// <typeparam name="TMessage">The type of message to send.</typeparam>
public abstract class ServicePlatformSender<TMessage>
{
    /// <summary>
    /// Sends a message to the Particular Service Platform.
    /// </summary>
    public abstract Task Send(TMessage message, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends the message with a wire name that differs from the CLR type name, outside of any message processing.
    /// </summary>
    internal virtual Task Send(TMessage message, string enclosedMessageType, IReadOnlyDictionary<string, string> additionalHeaders, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    /// <summary>
    /// Adds the message to the outgoing operations of the message being processed, so it commits with it.
    /// </summary>
    internal virtual Task Send(TMessage message, string enclosedMessageType, IReadOnlyDictionary<string, string> additionalHeaders, IBehaviorContext context) => throw new NotSupportedException();
}
