#nullable enable

namespace NServiceBus;

using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Pipeline;
using Serialization;

sealed class SelectOutgoingSerializerBehavior(OutgoingSerializerSelector selector, ILogger<SelectOutgoingSerializerBehavior> logger) : IBehavior<IOutgoingLogicalMessageContext, IOutgoingLogicalMessageContext>
{
    public Task Invoke(IOutgoingLogicalMessageContext context, Func<IOutgoingLogicalMessageContext, Task> next)
    {
        if (!context.ShouldSkipSerialization())
        {
            var serializer = selector.Select(context, logger);
            if (serializer != null)
            {
                context.Extensions.Set(new SelectedOutgoingSerializer(context.MessageId, serializer));
            }
        }

        return next(context);
    }
}

// Carries the message ID because ContextBag.TryGet also reads parent bags.
sealed record SelectedOutgoingSerializer(string MessageId, IMessageSerializer Serializer);