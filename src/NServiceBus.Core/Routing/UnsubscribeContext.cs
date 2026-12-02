namespace NServiceBus;

using System;
using Extensibility;
using Pipeline;

class UnsubscribeContext : BehaviorContext, IUnsubscribeContext, IOperationPropertiesOwner
{
    public UnsubscribeContext(IBehaviorContext parentContext, Type eventType, ContextBag extensions)
        : base(parentContext)
    {
        ArgumentNullException.ThrowIfNull(parentContext);
        ArgumentNullException.ThrowIfNull(eventType);
        ArgumentNullException.ThrowIfNull(extensions);

        Merge(extensions);
        OperationProperties = extensions;

        EventType = eventType;
    }

    public Type EventType { get; }

    public ContextBag OperationProperties { get; }
}