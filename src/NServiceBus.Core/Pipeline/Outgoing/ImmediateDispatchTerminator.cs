#nullable enable

namespace NServiceBus;

using System.Linq;
using System.Threading.Tasks;
using Pipeline;
using Transport;

class ImmediateDispatchTerminator(IMessageDispatcher dispatcher) : PipelineTerminator<IDispatchContext>
{
    protected override async Task Terminate(IDispatchContext context)
    {
        var transaction = context.Extensions.GetOrCreate<TransportTransaction>();
        var operations = context.Operations as TransportOperation[] ?? context.Operations.ToArray();

        var tracker = HeaderTracker.Find(context.Extensions);
        var dispatched = false;
        try
        {
            await dispatcher.Dispatch(new TransportOperations(operations), transaction, context.CancellationToken).ConfigureAwait(false);
            dispatched = true;
        }
        finally
        {
            // After a failed dispatch, ownership of the headers is ambiguous (partial transport consumption,
            // observers), so they are unregistered and leak to the GC instead of being pooled.
            if (!dispatched)
            {
                tracker?.Abandon(operations);
            }
        }

        // Operations parked earlier were suspended; now that they are dispatched the owning invocation may return them.
        tracker?.Resume(operations);
    }
}