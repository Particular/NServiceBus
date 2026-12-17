#nullable enable

namespace NServiceBus.Extensibility;

using System;
using System.Threading.Tasks;
using Pipeline;

public partial class ContextBag
{
    internal Func<IBehaviorContext, Task> Invoker { get; set; }

    internal MessageOperations MessageOperations
    {
        get => Get<MessageOperations>();
        set => Set(value);
    }

    internal IPipelineCache PipelineCache
    {
        get => Get<IPipelineCache>();
        set => Set(value);
    }
}
