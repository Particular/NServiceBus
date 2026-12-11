#nullable enable

namespace NServiceBus.Sagas;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Extensibility;
using Persistence;

/// <summary>
/// Stores the timeouts of sagas. A persistence registers an implementation next to <see cref="ISagaPersister"/>
/// and declares <see cref="StorageType.SagasOptions.SupportsTimeoutManagement"/>.
/// </summary>
/// <remarks>
/// Implementations must commit changes in the same storage session as the saga, return payload bytes unchanged,
/// remove the timeouts of a saga when <see cref="ISagaPersister.Complete"/> removes the saga, and impose no cap on
/// the number of timeouts per saga.
/// </remarks>
[Experimental("NSBEXP0001")]
public interface ISagaTimeoutPersister
{
    /// <summary>
    /// Returns whether the saga has at least one stored timeout.
    /// </summary>
    ValueTask<bool> HasTimeouts(Type sagaDataType, Guid sagaId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a single timeout of the saga, or null when it does not exist.
    /// </summary>
    ValueTask<SagaTimeoutRecord?> Get(Type sagaDataType, Guid sagaId, string timeoutId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams the timeouts of the saga that match the filter.
    /// </summary>
    IAsyncEnumerable<SagaTimeoutRecord> Enumerate(Type sagaDataType, Guid sagaId, SagaTimeoutFilter filter, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores a new timeout.
    /// </summary>
    Task Request(SagaTimeoutRecord timeout, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the message ID, version, due time, payload and headers of an existing timeout.
    /// </summary>
    Task Reschedule(SagaTimeoutRecord timeout, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a timeout because it was canceled.
    /// </summary>
    Task Cancel(Type sagaDataType, Guid sagaId, string timeoutId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes a timeout because it fired.
    /// </summary>
    Task MarkFired(Type sagaDataType, Guid sagaId, string timeoutId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default);
}
