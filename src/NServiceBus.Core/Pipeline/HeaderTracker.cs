#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using Extensibility;
using Transport;

/// <summary>
/// Tracks the header dictionaries rented during one pipeline invocation and returns them to the pool when it ends.
/// Dictionaries are registered when rented. Whoever learns that a dictionary must not be recycled
/// (a failed dispatch, an operation parked for a later dispatch) unregisters it, and a parked operation
/// that is dispatched successfully later registers it again.
/// </summary>
sealed class HeaderTracker(HeaderPool pool)
{
    // Rent sites that run outside of any tracked invocation fall back to an untracked rent, which is left to the GC.
    public static Dictionary<string, string> Rent(ContextBag extensions, HeaderPool fallbackPool, int capacity) =>
        extensions.TryGet<HeaderTracker>(out var tracker) ? tracker.Rent(capacity) : fallbackPool.Rent(capacity);

    public static HeaderTracker? Find(ContextBag extensions) => extensions.TryGet<HeaderTracker>(out var tracker) ? tracker : null;

    public Dictionary<string, string> Rent(int capacity) => pool.RentRegistered(capacity, ref registered);

    // The operations' headers are still in use: a parked operation will be dispatched later, maybe by someone else.
    public void Suspend(IEnumerable<TransportOperation> operations)
    {
        foreach (var operation in operations)
        {
            _ = pool.TrySuspend(operation.Message.Headers);
        }
    }

    // The dispatch of the operations succeeded: a parked operation is safe to recycle again.
    public void Resume(IEnumerable<TransportOperation> operations)
    {
        foreach (var operation in operations)
        {
            _ = pool.TryResume(operation.Message.Headers);
        }
    }

    // The dispatch of the operations failed: the transport may have consumed them partially, never recycle them.
    public void Abandon(IEnumerable<TransportOperation> operations)
    {
        foreach (var operation in operations)
        {
            pool.Abandon(operation.Message.Headers);
        }
    }

    public void ReturnAll() => pool.ReturnRegistered(ref registered);

    public ReturnScope Track() => new(this);

    Dictionary<string, string>? registered;

    internal readonly struct ReturnScope(HeaderTracker tracker) : IDisposable
    {
        public void Dispose() => tracker.ReturnAll();
    }
}
