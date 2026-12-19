namespace NServiceBus.Routing;

using System.Collections.Generic;

/// <summary>
/// A routing strategy for unicast routing.
/// </summary>
public class UnicastRoutingStrategy : RoutingStrategy
{
    /// <summary>
    /// Creates new routing strategy.
    /// </summary>
    public UnicastRoutingStrategy(string destination)
    {
        Destination = destination;
    }

    /// <summary>
    /// Applies the routing strategy to the message.
    /// </summary>
    /// <param name="headers">Message headers.</param>
    public override AddressTag Apply(Dictionary<string, string> headers)
    {
        return new UnicastAddressTag(Destination);
    }

    // Spike: exposes the address and, when the router resolved it from a logical endpoint, the endpoint name, so outgoing serializer selection can read them before serialization.
    internal string Destination { get; }

#nullable enable
    internal string? Endpoint { get; init; }
#nullable restore
}