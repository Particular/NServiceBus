#nullable enable

namespace NServiceBus.Core.Tests.Sagas.Timeouts;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NServiceBus.Extensibility;
using NServiceBus.Sagas;
using NServiceBus.Persistence;

class FakeSagaTimeoutPersister : ISagaTimeoutPersister
{
    public Dictionary<string, SagaTimeoutRecord> Stored { get; } = [];

    public List<string> Calls { get; } = [];

    public ValueTask<bool> HasTimeouts(Type sagaDataType, Guid sagaId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        Calls.Add("HasTimeouts");
        return new(Stored.Count > 0);
    }

    public ValueTask<SagaTimeoutRecord?> Get(Type sagaDataType, Guid sagaId, string timeoutId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        Calls.Add($"Get:{timeoutId}");
        return new(Stored.GetValueOrDefault(timeoutId));
    }

    public async IAsyncEnumerable<SagaTimeoutRecord> Enumerate(Type sagaDataType, Guid sagaId, SagaTimeoutFilter filter, ISynchronizedStorageSession session, ContextBag context, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Calls.Add("Enumerate");
        foreach (var record in Stored.Values.Where(r => filter.TypeName is null || r.TypeName == filter.TypeName).ToArray())
        {
            await Task.Yield();
            yield return record;
        }
    }

    public Task Request(SagaTimeoutRecord timeout, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        Calls.Add($"Request:{timeout.TimeoutId}");
        Stored.Add(timeout.TimeoutId, timeout);
        return Task.CompletedTask;
    }

    public Task Reschedule(SagaTimeoutRecord timeout, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        Calls.Add($"Reschedule:{timeout.TimeoutId}:{timeout.Version}");
        Stored[timeout.TimeoutId] = timeout;
        return Task.CompletedTask;
    }

    public Task Cancel(Type sagaDataType, Guid sagaId, string timeoutId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        Calls.Add($"Cancel:{timeoutId}");
        Stored.Remove(timeoutId);
        return Task.CompletedTask;
    }

    public Task MarkFired(Type sagaDataType, Guid sagaId, string timeoutId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
    {
        Calls.Add($"MarkFired:{timeoutId}");
        Stored.Remove(timeoutId);
        return Task.CompletedTask;
    }
}
