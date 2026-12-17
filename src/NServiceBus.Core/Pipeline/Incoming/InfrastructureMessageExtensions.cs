#nullable enable

namespace NServiceBus;

using System;
using System.Diagnostics.CodeAnalysis;
using Pipeline;

/// <summary>
/// Extensions for behaviors and mutators that have to treat messages sent by Particular infrastructure differently.
/// </summary>
public static class InfrastructureMessageExtensions
{
    extension(IIncomingContext context)
    {
        /// <summary>
        /// Returns <c>true</c> when the message was sent by Particular infrastructure, for example ServiceControl, and is not a business message.
        /// User behaviors and mutators that assume a business message should step aside for it.
        /// </summary>
        [Experimental("NSBEXP0002")]
        public bool IsInfrastructureMessage()
        {
            ArgumentNullException.ThrowIfNull(context);
            return context.MessageHeaders.TryGetValue(Headers.InfrastructureMessage, out var value) && string.Equals(value, bool.TrueString, StringComparison.OrdinalIgnoreCase);
        }
    }
}
