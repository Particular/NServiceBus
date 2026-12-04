#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Threading;
using Utils;

/// <summary>
/// A lock-free list of dictionaries that were rented from one <see cref="DictionaryPool{TKey, TValue}"/> and
/// will be returned to it together, once whoever owns the list is done with all of them.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="TryDefer"/> is a single CAS push and <see cref="ReturnAll"/> is a single exchange plus a walk, with no
/// allocation: the list is intrusive, so each dictionary carries its own link
/// (<see cref="DictionaryPool{TKey, TValue}.Pooled.NextDeferred"/>) and the list itself is just a head reference.
/// Pushes may race with each other and with a drain. A dictionary that is pushed after a drain started simply
/// stays on the list for the next drain.
/// </para>
/// <para>
/// This is a mutable struct so that an owner can hold it in a field without an extra allocation. Keep it in a
/// non-readonly field and never copy it: a copy would have its own head.
/// </para>
/// </remarks>
struct DeferredReturnList<TKey, TValue>(DictionaryPool<TKey, TValue> pool) where TKey : notnull
{
    /// <summary>
    /// True if no dictionary is currently deferred. Intended for diagnostics and testing.
    /// </summary>
    internal readonly bool IsEmpty => Volatile.Read(in head) is null;

    /// <summary>
    /// Defers the return of a rented dictionary until <see cref="ReturnAll"/>. Only a rented instance of this list's pool
    /// can be deferred; foreign, already returned, and already deferred instances are rejected and left unchanged.
    /// </summary>
    internal bool TryDefer(Dictionary<TKey, TValue> dictionary)
    {
        ArgumentNullException.ThrowIfNull(dictionary);

        var node = pool.TryClaimForDeferral(dictionary);
        if (node is null)
        {
            return false;
        }

        DictionaryPool<TKey, TValue>.Pooled? current;
        do
        {
            current = Volatile.Read(in head);
            node.NextDeferred = current;
        } while (!ReferenceEquals(Interlocked.CompareExchange(ref head, node, current), current));

        if (DictionaryPoolEventSource.Log.IsEnabled(EventLevel.Verbose, EventKeywords.None))
        {
            DictionaryPoolEventSource.Log.DictionaryDeferred(pool.PoolId, node.Count);
        }

        return true;
    }

    /// <summary>
    /// Takes every deferred dictionary off the list and returns it to the pool.
    /// Safe to call with an empty list and safe to call more than once.
    /// </summary>
    internal void ReturnAll()
    {
        var node = Interlocked.Exchange(ref head, null);

        while (node is not null)
        {
            var following = node.NextDeferred;
            node.NextDeferred = null;
            pool.ReturnClaimed(node);
            node = following;
        }
    }

    DictionaryPool<TKey, TValue>.Pooled? head;
}
