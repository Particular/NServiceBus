namespace NServiceBus;

using System.Collections.Generic;
using System.Threading;
using Core.Tests.Pipeline;
using Transport;

sealed class FakeRootContext : PipelineRootContext
{
    public FakeRootContext(HeaderPool headerPool)
        : base(new ThrowingServiceProvider(), new TestableMessageOperations(), new ThrowingPipelineCache(), headerPool, CancellationToken.None) =>
        this.headerPool = headerPool;

    public FakeRootContext() : this(HeaderPool.AlwaysAllocate)
    {
    }

    // Rents a dictionary that is registered with this root, like the rent sites in the pipeline do.
    public Dictionary<string, string> RentHeaders() => HeaderTracker.Rent(Extensions, headerPool, 0);

    // Ends the invocation: returns every dictionary that is still registered.
    public void DrainHeaders() => TrackHeaderReturns().Dispose();

    readonly HeaderPool headerPool;
}
