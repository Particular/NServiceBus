namespace NServiceBus;

using System;
using Extensibility;
using Pipeline;

class SubscribeContext : BehaviorContext, ISubscribeContext, IOperationPropertiesOwner
{
    public SubscribeContext(IBehaviorContext parentContext, Type[] eventTypes, ContextBag extensions)
        : base(parentContext)
    {
        ArgumentNullException.ThrowIfNull(parentContext);
        ArgumentNullException.ThrowIfNull(eventTypes);
        ArgumentNullException.ThrowIfNull(extensions);

        Merge(extensions);
        OperationProperties = extensions;

        EventTypes = eventTypes;
    }

    public Type[] EventTypes { get; }

    public ContextBag OperationProperties { get; }
}