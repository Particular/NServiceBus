#nullable enable

namespace NServiceBus.Sagas;

using System.Diagnostics.CodeAnalysis;
using Extensibility;

/// <summary>
/// Optional hook for persistences that pick storage per message, for example per tenant. A persistence registers it in DI.
/// </summary>
/// <remarks>
/// Core writes the value from <see cref="GetRouting"/> to the <c>NServiceBus.SagaTimeouts.Routing</c> header of timeout events and
/// rescheduled timeout messages, and passes the header value of a control command to <see cref="ApplyRouting"/> before the storage session opens.
/// </remarks>
[Experimental("NSBEXP0001")]
public interface ISagaTimeoutRouting
{
    /// <summary>
    /// Returns the routing of the message being processed, or null when the message has none.
    /// </summary>
    string? GetRouting(ContextBag context);

    /// <summary>
    /// Makes the persistence use the routing of a control command for the storage session that is opened next.
    /// </summary>
    void ApplyRouting(string routing, ContextBag context);
}
