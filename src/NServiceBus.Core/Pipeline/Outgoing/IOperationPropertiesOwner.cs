#nullable enable

namespace NServiceBus;

using Extensibility;

interface IOperationPropertiesOwner
{
    ContextBag? OperationProperties { get; }
}
