#nullable enable

namespace NServiceBus.Extensibility;

using System;
using Pipeline;
using Transport;

/// <summary>
/// Provides hidden access to the extension context.
/// </summary>
public static class ExtendableOptionsExtensions
{
    /// <summary>
    /// Gets access to a "bucket" that allows the developer to pass information from extension methods down to behaviors.
    /// </summary>
    public static ContextBag GetExtensions(this ExtendableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.Context;
    }

    /// <summary>
    /// Gets access to the <see cref="DispatchProperties"/> passed to the dispatcher.
    /// </summary>
    public static DispatchProperties GetDispatchProperties(this ExtendableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.DispatchProperties;
    }

    /// <summary>
    /// Get readonly access to the <see cref="ContextBag"/> used by the <see cref="ExtendableOptions"/> to capture any operation properties.
    /// </summary>
    public static IReadOnlyContextBag GetOperationProperties(this IOutgoingContext behaviorContext) => GetOperationProperties(behaviorContext, (behaviorContext as OutgoingContext)?.OperationProperties);

    /// <summary>
    /// Get readonly access to the <see cref="ContextBag"/> used by the <see cref="ExtendableOptions"/> to capture any operation properties.
    /// </summary>
    public static IReadOnlyContextBag GetOperationProperties(this IUnsubscribeContext behaviorContext) => GetOperationProperties(behaviorContext, (behaviorContext as UnsubscribeContext)?.OperationProperties);

    /// <summary>
    /// Get readonly access to the <see cref="ContextBag"/> used by the <see cref="ExtendableOptions"/> to capture any operation properties.
    /// </summary>
    public static IReadOnlyContextBag GetOperationProperties(this ISubscribeContext behaviorContext) => GetOperationProperties(behaviorContext, (behaviorContext as SubscribeContext)?.OperationProperties);

    /// <summary>
    /// Get readonly access to the <see cref="ContextBag"/> used by the <see cref="ExtendableOptions"/> to capture any operation properties.
    /// </summary>
    public static IReadOnlyContextBag GetOperationProperties(this IRoutingContext behaviorContext) => GetOperationProperties(behaviorContext, (behaviorContext as OutgoingContext)?.OperationProperties);

    static ContextBag GetOperationProperties(IBehaviorContext behaviorContext, ContextBag? operationProperties)
    {
        ArgumentNullException.ThrowIfNull(behaviorContext);
        return operationProperties ?? behaviorContext.Extensions; // fallback behavior, e.g. when invoking the outgoing pipeline without using MessageOperation API.
    }
}