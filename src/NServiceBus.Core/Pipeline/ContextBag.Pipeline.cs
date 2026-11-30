#nullable enable

namespace NServiceBus.Extensibility;

public partial class ContextBag
{
    internal ContextBag? OperationProperties { get; set; }

    internal bool SkipSerialization { get; set; }
}
