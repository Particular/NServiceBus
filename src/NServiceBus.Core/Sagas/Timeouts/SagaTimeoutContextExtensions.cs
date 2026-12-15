#nullable enable

namespace NServiceBus;

using System;
using System.Diagnostics.CodeAnalysis;
using Pipeline;

/// <summary>
/// Extensions for behaviors and mutators that have to treat saga timeout control messages differently.
/// </summary>
public static class SagaTimeoutContextExtensions
{
    extension(IIncomingContext context)
    {
        /// <summary>
        /// Returns <c>true</c> when the incoming message is a control message that ServiceControl sent to the endpoint, for example to reschedule a saga timeout.
        /// User behaviors and mutators that assume a business message should step aside for it.
        /// </summary>
        [Experimental("NSBEXP0001")]
        public bool IsControlMessage()
        {
            ArgumentNullException.ThrowIfNull(context);
            return context.MessageHeaders.TryGetValue(SagaTimeoutHeaders.Control, out var value) && string.Equals(value, bool.TrueString, StringComparison.OrdinalIgnoreCase);
        }
    }
}
