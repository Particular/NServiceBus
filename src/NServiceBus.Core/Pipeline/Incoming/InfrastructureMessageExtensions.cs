#nullable enable

namespace NServiceBus;

using System;
using Pipeline;

/// <summary>
/// Extensions for behaviors and mutators that have to treat messages sent by Particular infrastructure, such as ServiceControl, differently from business messages.
/// </summary>
public static class InfrastructureMessageExtensions
{
    extension(IIncomingContext context)
    {
        /// <summary>
        /// Returns <c>true</c> when the message was sent by Particular infrastructure, for example ServiceControl, and is not a business message.
        /// User behaviors and mutators that assume a business message should step aside for it.
        /// </summary>
        /// <remarks>
        /// The result is based on the <c>NServiceBus.InfrastructureMessage</c> header (<see cref="Headers.InfrastructureMessage"/>), compared with <c>true</c> ignoring case.
        /// Core only lets the header through on the infrastructure receiver, so a business message cannot claim to be an infrastructure message.
        /// </remarks>
        /// <returns><c>true</c> for an infrastructure message, otherwise <c>false</c>.</returns>
        public bool IsInfrastructureMessage()
        {
            ArgumentNullException.ThrowIfNull(context);
            return context.MessageHeaders.TryGetValue(Headers.InfrastructureMessage, out var value) && string.Equals(value, bool.TrueString, StringComparison.OrdinalIgnoreCase);
        }
    }
}
