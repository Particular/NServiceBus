#nullable enable

namespace NServiceBus;

using System;
using System.Threading;
using Extensibility;
using Transport;

class PipelineRootContext : BehaviorContext
{
    public PipelineRootContext(IServiceProvider builder, MessageOperations messageOperations, IPipelineCache pipelineCache, HeaderPool headerPool, CancellationToken cancellationToken, ContextBag? parentContext = null)
        : base(parentContext, cancellationToken)
    {
        headerTracker = new HeaderTracker(headerPool);
        Set(headerTracker);
        Set(messageOperations);
        Set(builder);
        Set(pipelineCache);
    }

    internal HeaderTracker.ReturnScope TrackHeaderReturns() => headerTracker.Track();

    readonly HeaderTracker headerTracker;
}
