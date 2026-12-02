#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using Extensibility;
using Pipeline;

class OutgoingPublishContext : OutgoingContext, IOutgoingPublishContext, IOperationPropertiesOwner
{
    public OutgoingPublishContext(OutgoingLogicalMessage message, string messageId, Dictionary<string, string> headers, ContextBag extensions, IBehaviorContext parentContext)
        : base(messageId, headers, parentContext)
    {
        ArgumentNullException.ThrowIfNull(parentContext);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(extensions);

        Message = message;

        Merge(extensions);
        OperationProperties = extensions;

    }

    public OutgoingLogicalMessage Message { get; }

    public ContextBag OperationProperties { get; }
}