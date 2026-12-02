#nullable enable

namespace NServiceBus;

using System;
using Pipeline;

/// <summary>
/// Allows users to control serialization.
/// </summary>
public static class SerializationContextExtensions
{
    /// <summary>
    /// Requests the serializer to skip serializing the message.
    /// </summary>
    /// <remarks>
    /// This can be used by an extension point needs to take control of the serialization.
    /// For example the Callbacks implementation that skips serialization and instead uses
    /// headers for passing the enum or int value.
    /// </remarks>
    public static void SkipSerialization(this IOutgoingLogicalMessageContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context is ISkipSerialization state)
        {
            state.SkipSerialization = true;
            return;
        }

        context.Extensions.Set($"{context.MessageId}:MessageSerialization.Skip", true);
    }

    /// <summary>
    /// The serializer should skip serializing the message.
    /// </summary>
    public static bool ShouldSkipSerialization(this IOutgoingLogicalMessageContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context is ISkipSerialization state)
        {
            return state.SkipSerialization;
        }

        return context.Extensions.TryGet($"{context.MessageId}:MessageSerialization.Skip", out bool shouldSkipSerialization) && shouldSkipSerialization;
    }
}