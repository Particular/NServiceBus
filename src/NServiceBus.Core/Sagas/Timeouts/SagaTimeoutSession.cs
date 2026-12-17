#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Extensibility;
using Persistence;
using Sagas;
using Unicast.Messages;

/// <summary>
/// The timeout state of one saga instance while one message is handled. It records the changes the saga makes, serves reads
/// that include those changes, and applies them to the persister after the saga is saved.
/// </summary>
sealed class SagaTimeoutSession
{
    SagaTimeoutSession(Type sagaType, string? unavailableReason)
    {
        SagaType = sagaType;
        UnavailableReason = unavailableReason;
    }

    public static SagaTimeoutSession CreateUnavailable(Type sagaType, string reason) => new(sagaType, reason);

    /// <summary>
    /// A session for a saga that does not manage timeouts but still has to remove the timeout that fired.
    /// </summary>
    public static SagaTimeoutSession CreateFiringOnly(Type sagaType, Type sagaDataType, string reason, ISagaTimeoutPersister persister, ISynchronizedStorageSession storageSession, ContextBag context, SagaTimeoutRecord firedTimeout) =>
        new(sagaType, reason)
        {
            SagaDataType = sagaDataType,
            persister = persister,
            storageSession = storageSession,
            context = context,
            FiredTimeout = firedTimeout
        };

    public static SagaTimeoutSession CreateActive(Type sagaType, Type sagaDataType, ISagaTimeoutPersister persister, ISagaTimeoutRouting? routing, SagaTimeoutSerializer serializer, MessageMetadataRegistry messageMetadataRegistry,
        ISynchronizedStorageSession storageSession, ContextBag context, bool sagaIsNew, SagaTimeoutRecord? firedTimeout) =>
        new(sagaType, null)
        {
            SagaDataType = sagaDataType,
            routing = routing,
            persister = persister,
            Serializer = serializer,
            messageMetadataRegistry = messageMetadataRegistry,
            storageSession = storageSession,
            context = context,
            sagaIsNew = sagaIsNew,
            FiredTimeout = firedTimeout
        };

    public Type SagaType { get; }

    public Type SagaDataType { get; private init; } = null!;

    public string? UnavailableReason { get; }

    public bool IsActive => UnavailableReason is null;

    public SagaTimeoutSerializer Serializer { get; private init; } = null!;

    public SagaTimeoutRecord? FiredTimeout { get; private init; }

    public IReadOnlyList<SagaTimeoutChange> Changes => changes;

    public void ThrowIfUnavailable(string api)
    {
        if (UnavailableReason is not null)
        {
            throw new InvalidOperationException($"'{api}' cannot be used by saga '{SagaType.FullName}': {UnavailableReason}");
        }
    }

    public string BuildHeaderContentType() => Serializer.ContentType;

    public string GetEnclosedMessageTypes(Type messageType) => messageMetadataRegistry!.GetMessageMetadata(messageType).MessageHierarchySerialized;

    /// <summary>
    /// Returns the headers with the routing of the current message, when the persistence routes per message.
    /// </summary>
    public Dictionary<string, string> WithRouting(IReadOnlyDictionary<string, string> headers)
    {
        var copy = new Dictionary<string, string>(headers);
        if (routing?.GetRouting(context!) is { } value)
        {
            copy[SagaTimeoutHeaders.Routing] = value;
        }

        return copy;
    }

    public void Request(SagaTimeoutRecord record)
    {
        record = record with { Headers = WithRouting(record.Headers) };
        overlay[record.TimeoutId] = record;
        operations.Add(new Operation(OperationKind.Request, record, record.TimeoutId));
        changes.Add(new SagaTimeoutChange(SagaTimeoutChangeKind.Requested, record.TimeoutId, record));
    }

    public async ValueTask<SagaTimeoutRecord?> Get(Guid sagaId, string timeoutId, CancellationToken cancellationToken = default)
    {
        if (overlay.TryGetValue(timeoutId, out var local))
        {
            return local;
        }

        if (!await PersistedHasTimeouts(sagaId, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return await persister!.Get(SagaDataType, sagaId, timeoutId, storageSession!, context!, cancellationToken).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<SagaTimeoutRecord> Enumerate(Guid sagaId, SagaTimeoutFilter filter, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (await PersistedHasTimeouts(sagaId, cancellationToken).ConfigureAwait(false))
        {
            await foreach (var record in persister!.Enumerate(SagaDataType, sagaId, filter, storageSession!, context!, cancellationToken).ConfigureAwait(false))
            {
                if (!overlay.ContainsKey(record.TimeoutId))
                {
                    yield return record;
                }
            }
        }

        foreach (var record in overlay.Values.Where(r => r is not null && Matches(filter, r)).ToArray())
        {
            yield return record!;
        }
    }

    static bool Matches(SagaTimeoutFilter filter, SagaTimeoutRecord record) =>
        (filter.TypeName is null || filter.TypeName == record.TypeName)
        && (filter.DueFrom is null || record.DueAt >= filter.DueFrom)
        && (filter.DueTo is null || record.DueAt <= filter.DueTo);

    public void Track(ITrackedSagaTimeout timeout) => tracked[timeout.Record.TimeoutId] = timeout;

    public bool TryGetTracked(string timeoutId, out ITrackedSagaTimeout? timeout) => tracked.TryGetValue(timeoutId, out timeout);

    public async Task<bool> Reschedule(Guid sagaId, string timeoutId, DateTimeOffset newDue, CancellationToken cancellationToken = default)
    {
        var existing = await Get(sagaId, timeoutId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            Reject(timeoutId, "timeoutNotFound", "reschedule");
            return false;
        }

        RescheduleCore(existing, newDue);
        return true;
    }

    /// <summary>
    /// Reschedules a timeout on behalf of an operator, optionally replacing the payload.
    /// </summary>
    public void RescheduleFromControl(SagaTimeoutRecord existing, DateTimeOffset newDue, SagaTimeoutPayloadDto? newPayload) =>
        RescheduleCore(existing, newDue, newPayload);

    void RescheduleCore(SagaTimeoutRecord existing, DateTimeOffset newDue, SagaTimeoutPayloadDto? newPayload = null)
    {
        var payload = existing.Payload;
        var contentType = existing.ContentType;
        var headers = existing.Headers;

        if (newPayload is not null)
        {
            payload = newPayload.Bytes;
            contentType = newPayload.ContentType;
            headers = WithContentType(headers, contentType);
        }

        if (tracked.TryGetValue(existing.TimeoutId, out var trackedTimeout))
        {
            payload = Serializer.Serialize(trackedTimeout.PayloadInstance);
            contentType = Serializer.ContentType;
            headers = WithContentType(headers, contentType);
            trackedTimeout.Handled = true;
        }

        var updated = existing with
        {
            MessageId = CombGuid.Generate().ToString(),
            Version = existing.Version + 1,
            DueAt = newDue,
            Payload = payload,
            ContentType = contentType,
            Headers = WithRouting(headers)
        };

        trackedTimeout?.Record = updated;

        overlay[updated.TimeoutId] = updated;
        operations.Add(new Operation(OperationKind.Reschedule, updated, updated.TimeoutId));
        changes.Add(new SagaTimeoutChange(SagaTimeoutChangeKind.Rescheduled, updated.TimeoutId, updated));
    }

    public async Task<bool> Cancel(Guid sagaId, string timeoutId, CancellationToken cancellationToken = default)
    {
        var existing = await Get(sagaId, timeoutId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            Reject(timeoutId, "timeoutNotFound", "cancel");
            return false;
        }

        if (tracked.TryGetValue(timeoutId, out var trackedTimeout))
        {
            trackedTimeout.Handled = true;
        }

        overlay[timeoutId] = null;
        operations.Add(new Operation(OperationKind.Cancel, existing, timeoutId));
        changes.Add(new SagaTimeoutChange(SagaTimeoutChangeKind.Canceled, timeoutId, existing));
        return true;
    }

    void Reject(string timeoutId, string reason, string requestedChange) =>
        changes.Add(new SagaTimeoutChange(SagaTimeoutChangeKind.Rejected, timeoutId, null, reason, requestedChange));

    static Dictionary<string, string> WithContentType(IReadOnlyDictionary<string, string> headers, string contentType)
    {
        var copy = new Dictionary<string, string>(headers)
        {
            [Headers.ContentType] = contentType
        };
        return copy;
    }

    async ValueTask<bool> PersistedHasTimeouts(Guid sagaId, CancellationToken cancellationToken)
    {
        if (sagaIsNew)
        {
            return false;
        }

        persistedHasTimeouts ??= await persister!.HasTimeouts(SagaDataType, sagaId, storageSession!, context!, cancellationToken).ConfigureAwait(false);
        return persistedHasTimeouts.Value;
    }

    /// <summary>
    /// Removes the timeout that fired from storage before the saga is completed.
    /// </summary>
    public async Task MarkFiredBeforeComplete(Guid sagaId, CancellationToken cancellationToken = default)
    {
        if (FiredTimeout is null)
        {
            return;
        }

        await MarkFiredIfUntouched(sagaId, cancellationToken).ConfigureAwait(false);
        changes.Add(new SagaTimeoutChange(SagaTimeoutChangeKind.Triggered, FiredTimeout.TimeoutId, FiredTimeout));
    }

    async Task MarkFiredIfUntouched(Guid sagaId, CancellationToken cancellationToken)
    {
        // A handler that reschedules or cancels the timeout that fired replaces the stored timeout, so removing it would drop the new one.
        if (FiredTimeout is null || operations.Any(o => o.TimeoutId == FiredTimeout.TimeoutId))
        {
            return;
        }

        await persister!.MarkFired(SagaDataType, sagaId, FiredTimeout.TimeoutId, storageSession!, context!, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Detects payload edits, then applies every recorded change to the persister. Called after the saga was saved.
    /// </summary>
    /// <returns>The final timeout records whose timeout message has to be dispatched.</returns>
    public async Task<IReadOnlyList<SagaTimeoutRecord>> Apply(Guid sagaId, CancellationToken cancellationToken = default)
    {
        DetectPayloadEdits();

        foreach (var operation in operations)
        {
            switch (operation.Kind)
            {
                case OperationKind.Request:
                    await persister!.Request(operation.Record, storageSession!, context!, cancellationToken).ConfigureAwait(false);
                    break;
                case OperationKind.Reschedule:
                    await persister!.Reschedule(operation.Record, storageSession!, context!, cancellationToken).ConfigureAwait(false);
                    break;
                case OperationKind.Cancel:
                    await persister!.Cancel(SagaDataType, sagaId, operation.TimeoutId, storageSession!, context!, cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    throw new InvalidOperationException($"Unknown operation {operation.Kind}");
            }
        }

        if (FiredTimeout is not null)
        {
            await MarkFiredIfUntouched(sagaId, cancellationToken).ConfigureAwait(false);
            changes.Add(new SagaTimeoutChange(SagaTimeoutChangeKind.Triggered, FiredTimeout.TimeoutId, FiredTimeout));
        }

        var toDispatch = new List<SagaTimeoutRecord>();
        foreach (var id in operations.Where(o => o.Kind == OperationKind.Reschedule).Select(o => o.TimeoutId).Distinct())
        {
            if (overlay.TryGetValue(id, out var final) && final is not null)
            {
                toDispatch.Add(final);
            }
        }

        return toDispatch;
    }

    void DetectPayloadEdits()
    {
        foreach (var timeout in tracked.Values.Where(t => !t.Handled).ToArray())
        {
            var current = Serializer.Serialize(timeout.PayloadInstance);
            if (!current.Span.SequenceEqual(timeout.Baseline.Span))
            {
                RescheduleCore(timeout.Record, timeout.Record.DueAt);
            }
        }
    }

    ISagaTimeoutPersister? persister;
    ISagaTimeoutRouting? routing;
    MessageMetadataRegistry? messageMetadataRegistry;
    ISynchronizedStorageSession? storageSession;
    ContextBag? context;
    bool sagaIsNew;
    bool? persistedHasTimeouts;

    readonly Dictionary<string, SagaTimeoutRecord?> overlay = [];
    readonly Dictionary<string, ITrackedSagaTimeout> tracked = [];
    readonly List<Operation> operations = [];
    readonly List<SagaTimeoutChange> changes = [];

    enum OperationKind
    {
        Request,
        Reschedule,
        Cancel
    }

    readonly record struct Operation(OperationKind Kind, SagaTimeoutRecord Record, string TimeoutId);
}
