#nullable enable

namespace NServiceBus.Extensibility;

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Pipeline;

public partial class ContextBag
{
    internal Func<IBehaviorContext, Task> Invoker { get; set; }

    internal MessageOperations MessageOperations
    {
        get => root.messageOperations ?? ThrowPipelineStateNotSet<MessageOperations>(nameof(MessageOperations));
        set => root.messageOperations = value;
    }

    internal IPipelineCache PipelineCache
    {
        get => root.pipelineCache ?? ThrowPipelineStateNotSet<IPipelineCache>(nameof(PipelineCache));
        set => root.pipelineCache = value;
    }

    /// <summary>
    /// The tracing and metrics state of the message this bag belongs to. Held once on the root bag and reached
    /// from every child bag without a key lookup or a walk up the parent chain. Created on first access.
    /// </summary>
    internal PipelineTelemetry Telemetry => root.telemetry ??= new PipelineTelemetry();

    internal ContextBag? OperationProperties { get; set; }

    internal bool SkipSerialization { get; set; }

    [DoesNotReturn]
    static T ThrowPipelineStateNotSet<T>(string name) => throw new InvalidOperationException($"The context does not have a value for '{name}'. A pipeline root context sets this value.");

    MessageOperations? messageOperations;
    IPipelineCache? pipelineCache;
    PipelineTelemetry? telemetry;
}
