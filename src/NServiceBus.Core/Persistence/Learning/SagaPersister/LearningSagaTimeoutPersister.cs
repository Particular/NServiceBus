#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Extensibility;
using Persistence;
using Sagas;

/// <summary>
/// Stores saga timeouts in a file next to the saga file. Changes are applied when the storage session completes, like saga changes.
/// </summary>
sealed class LearningSagaTimeoutPersister(SagaManifestCollection sagaManifests) : ISagaTimeoutPersister
{
    public ValueTask<bool> HasTimeouts(Type sagaDataType, Guid sagaId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
        => new(File.Exists(GetPath(sagaDataType, sagaId)));

    public async ValueTask<SagaTimeoutRecord?> Get(Type sagaDataType, Guid sagaId, string timeoutId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        var timeouts = await LearningTimeoutsFile.Read(GetPath(sagaDataType, sagaId), sagaDataType, cancellationToken).ConfigureAwait(false);
        return timeouts.Find(t => t.TimeoutId == timeoutId);
    }

    public async IAsyncEnumerable<SagaTimeoutRecord> Enumerate(Type sagaDataType, Guid sagaId, SagaTimeoutFilter filter, ISynchronizedStorageSession session, ContextBag context, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var timeouts = await LearningTimeoutsFile.Read(GetPath(sagaDataType, sagaId), sagaDataType, cancellationToken).ConfigureAwait(false);
        foreach (var timeout in timeouts.Where(t =>
                     (filter.TypeName is null || t.TypeName == filter.TypeName)
                     && (filter.DueFrom is null || t.DueAt >= filter.DueFrom)
                     && (filter.DueTo is null || t.DueAt <= filter.DueTo)))
        {
            yield return timeout;
        }
    }

    public Task Request(SagaTimeoutRecord timeout, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        var path = GetPath(timeout.SagaDataType, timeout.SagaId);
        Defer(session, path, timeout.SagaDataType, timeouts => timeouts.Add(timeout));
        return Task.CompletedTask;
    }

    public Task Reschedule(SagaTimeoutRecord timeout, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        var path = GetPath(timeout.SagaDataType, timeout.SagaId);
        Defer(session, path, timeout.SagaDataType, timeouts =>
        {
            timeouts.RemoveAll(t => t.TimeoutId == timeout.TimeoutId);
            timeouts.Add(timeout);
        });
        return Task.CompletedTask;
    }

    public Task Cancel(Type sagaDataType, Guid sagaId, string timeoutId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        Defer(session, GetPath(sagaDataType, sagaId), sagaDataType, timeouts => timeouts.RemoveAll(t => t.TimeoutId == timeoutId));
        return Task.CompletedTask;
    }

    public Task MarkFired(Type sagaDataType, Guid sagaId, string timeoutId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        Defer(session, GetPath(sagaDataType, sagaId), sagaDataType, timeouts => timeouts.RemoveAll(t => t.TimeoutId == timeoutId));
        return Task.CompletedTask;
    }

    static void Defer(ISynchronizedStorageSession session, string path, Type sagaDataType, Action<List<SagaTimeoutRecord>> change)
        => ((LearningSynchronizedStorageSession)session).Defer(new TimeoutChangeAction(path, sagaDataType, change));

    string GetPath(Type sagaDataType, Guid sagaId) => sagaManifests.GetForEntityType(sagaDataType).GetTimeoutsFilePath(sagaId);

    sealed class TimeoutChangeAction(string path, Type sagaDataType, Action<List<SagaTimeoutRecord>> change) : DeferredAction
    {
        public override async Task Execute(CancellationToken cancellationToken = default)
        {
            var timeouts = await LearningTimeoutsFile.Read(path, sagaDataType, cancellationToken).ConfigureAwait(false);
            change(timeouts);
            await LearningTimeoutsFile.Write(path, timeouts, cancellationToken).ConfigureAwait(false);
        }
    }
}
