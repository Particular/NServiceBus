#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Extensibility;
using Sagas;
using Particular.Obsoletes;

/// <summary>
/// This class is used to define sagas containing data and handling a message.
/// To handle more message types, implement <see cref="IHandleMessages{T}" />
/// for the relevant types.
/// To signify that the receipt of a message should start this saga,
/// implement <see cref="IAmStartedByMessages{T}" /> for the relevant message type.
/// </summary>
public abstract class Saga
{
    /// <summary>
    /// The saga's typed data.
    /// </summary>
    public IContainSagaData Entity { get; set; } = null!;

    /// <summary>
    /// Indicates that the saga is complete.
    /// In order to set this value, use the <see cref="MarkAsComplete" /> method.
    /// </summary>
    public bool Completed { get; private set; }

    /// <summary>
    /// Override this method in order to configure how this saga's data should be found.
    /// </summary>
    protected internal abstract void ConfigureHowToFindSaga(IConfigureHowToFindSagaWithMessage sagaMessageFindingConfiguration);

    /// <summary>
    /// Request for a timeout to occur at the given <see cref="DateTime" />.
    /// </summary>
    /// <param name="context">The context which is used to send the timeout.</param>
    /// <param name="at"><see cref="DateTimeOffset" /> to send timeout <typeparamref name="TTimeoutMessageType" />.</param>
    protected Task RequestTimeout<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(IMessageHandlerContext context, DateTimeOffset at) where TTimeoutMessageType : new()
    {
        return RequestTimeout(context, at, new TTimeoutMessageType());
    }

    /// <summary>
    /// Request for a timeout to occur at the given <see cref="DateTime" />.
    /// </summary>
    /// <param name="context">The context which is used to send the timeout.</param>
    /// <param name="at"><see cref="DateTimeOffset" /> to send timeout <paramref name="timeoutMessage" />.</param>
    /// <param name="timeoutMessage">The message to send after <paramref name="at" /> is reached.</param>
    protected Task RequestTimeout<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(IMessageHandlerContext context, DateTimeOffset at, TTimeoutMessageType timeoutMessage)
    {
        return RequestTimeoutCore(context, timeoutMessage, at, null);
    }

    /// <summary>
    /// Request for a timeout to occur within the give <see cref="TimeSpan" />.
    /// </summary>
    /// <param name="context">The context which is used to send the timeout.</param>
    /// <param name="within">Given <see cref="TimeSpan" /> to delay timeout message by.</param>
    protected Task RequestTimeout<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(IMessageHandlerContext context, TimeSpan within) where TTimeoutMessageType : new()
    {
        return RequestTimeout(context, within, new TTimeoutMessageType());
    }

    /// <summary>
    /// Request for a timeout to occur within the given <see cref="TimeSpan" />.
    /// </summary>
    /// <param name="context">The context which is used to send the timeout.</param>
    /// <param name="within">Given <see cref="TimeSpan" /> to delay timeout message by.</param>
    /// <param name="timeoutMessage">The message to send after <paramref name="within" /> expires.</param>
    protected Task RequestTimeout<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(IMessageHandlerContext context, TimeSpan within, TTimeoutMessageType timeoutMessage)
    {
        return RequestTimeoutCore(context, timeoutMessage, null, within);
    }

    /// <summary>
    /// Schedules a timeout at the given <see cref="DateTimeOffset" /> and returns its timeout ID. Behaves like
    /// <c>RequestTimeout</c>: the timeout is stored and the delayed timeout message is sent.
    /// </summary>
    /// <param name="context">The context which is used to send the timeout.</param>
    /// <param name="at">The time to send <typeparamref name="TTimeoutMessageType" />.</param>
    /// <returns>The timeout ID, which stays the same when the timeout is rescheduled.</returns>
    [Experimental("NSBEXP0001")]
    protected async Task<string> ScheduleTimeout<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(IMessageHandlerContext context, DateTimeOffset at) where TTimeoutMessageType : new()
        => await ScheduleTimeout(context, at, new TTimeoutMessageType()).ConfigureAwait(false);

    /// <summary>
    /// Schedules a timeout at the given <see cref="DateTimeOffset" /> and returns its timeout ID. Behaves like
    /// <c>RequestTimeout</c>: the timeout is stored and the delayed timeout message is sent.
    /// </summary>
    /// <param name="context">The context which is used to send the timeout.</param>
    /// <param name="at">The time to send <paramref name="timeoutMessage" />.</param>
    /// <param name="timeoutMessage">The message to send after <paramref name="at" /> is reached.</param>
    /// <returns>The timeout ID, which stays the same when the timeout is rescheduled.</returns>
    [Experimental("NSBEXP0001")]
    protected async Task<string> ScheduleTimeout<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(IMessageHandlerContext context, DateTimeOffset at, TTimeoutMessageType timeoutMessage)
    {
        ThrowIfTimeoutManagementUnavailable(nameof(ScheduleTimeout));
        return (await RequestTimeoutCore(context, timeoutMessage, at, null).ConfigureAwait(false))!;
    }

    /// <summary>
    /// Schedules a timeout within the given <see cref="TimeSpan" /> and returns its timeout ID. Behaves like
    /// <c>RequestTimeout</c>: the timeout is stored and the delayed timeout message is sent.
    /// </summary>
    /// <param name="context">The context which is used to send the timeout.</param>
    /// <param name="within">Given <see cref="TimeSpan" /> to delay timeout message by.</param>
    /// <returns>The timeout ID, which stays the same when the timeout is rescheduled.</returns>
    [Experimental("NSBEXP0001")]
    protected async Task<string> ScheduleTimeout<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(IMessageHandlerContext context, TimeSpan within) where TTimeoutMessageType : new()
        => await ScheduleTimeout(context, within, new TTimeoutMessageType()).ConfigureAwait(false);

    /// <summary>
    /// Schedules a timeout within the given <see cref="TimeSpan" /> and returns its timeout ID. Behaves like
    /// <c>RequestTimeout</c>: the timeout is stored and the delayed timeout message is sent.
    /// </summary>
    /// <param name="context">The context which is used to send the timeout.</param>
    /// <param name="within">Given <see cref="TimeSpan" /> to delay timeout message by.</param>
    /// <param name="timeoutMessage">The message to send after <paramref name="within" /> expires.</param>
    /// <returns>The timeout ID, which stays the same when the timeout is rescheduled.</returns>
    [Experimental("NSBEXP0001")]
    protected async Task<string> ScheduleTimeout<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(IMessageHandlerContext context, TimeSpan within, TTimeoutMessageType timeoutMessage)
    {
        ThrowIfTimeoutManagementUnavailable(nameof(ScheduleTimeout));
        return (await RequestTimeoutCore(context, timeoutMessage, null, within).ConfigureAwait(false))!;
    }

    /// <summary>
    /// Gets one stored timeout of this saga by its timeout ID.
    /// </summary>
    /// <param name="timeoutId">The timeout ID returned by <c>ScheduleTimeout</c>.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe.</param>
    /// <returns>The timeout, or <c>null</c> when it does not exist or has a different message type.</returns>
    [Experimental("NSBEXP0001")]
    protected async Task<SagaTimeout<TTimeoutMessageType>?> GetTimeout<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(string timeoutId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(timeoutId);
        var session = GetTimeoutSessionOrThrow(nameof(GetTimeout));

        var record = await session.Get(Entity.Id, timeoutId, cancellationToken).ConfigureAwait(false);
        if (record is null || record.TypeName != typeof(TTimeoutMessageType).FullName)
        {
            return null;
        }

        return GetOrTrack<TTimeoutMessageType>(session, record);
    }

    /// <summary>
    /// Finds the stored timeouts of this saga that have message type <typeparamref name="TTimeoutMessageType" /> and match the predicate.
    /// </summary>
    /// <remarks>
    /// Timeouts are streamed from storage and only the matches are kept. Changes to the payload of a returned timeout are stored when the message handling completes.
    /// </remarks>
    /// <param name="predicate">Selects the timeouts to return.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe.</param>
    [Experimental("NSBEXP0001")]
    protected async Task<IReadOnlyList<SagaTimeout<TTimeoutMessageType>>> FindTimeouts<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(Func<SagaTimeout<TTimeoutMessageType>, bool> predicate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var session = GetTimeoutSessionOrThrow(nameof(FindTimeouts));

        var matches = new List<SagaTimeout<TTimeoutMessageType>>();
        var filter = new SagaTimeoutFilter(typeof(TTimeoutMessageType).FullName);
        await foreach (var record in session.Enumerate(Entity.Id, filter, cancellationToken).ConfigureAwait(false))
        {
            var candidate = BuildTimeout<TTimeoutMessageType>(session, record);
            if (predicate(candidate))
            {
                matches.Add(GetOrTrack<TTimeoutMessageType>(session, record, candidate));
            }
        }

        return matches;
    }

    /// <summary>
    /// Reschedules a stored timeout of this saga to a new due time. A call for an unknown timeout does nothing.
    /// </summary>
    /// <param name="timeoutId">The timeout ID.</param>
    /// <param name="newDue">The new due time.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe.</param>
    [Experimental("NSBEXP0001")]
    protected async Task RescheduleTimeout(string timeoutId, DateTimeOffset newDue, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(timeoutId);
        var session = GetTimeoutSessionOrThrow(nameof(RescheduleTimeout));
        _ = await session.Reschedule(Entity.Id, timeoutId, newDue, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Cancels a stored timeout of this saga. A call for an unknown timeout does nothing.
    /// </summary>
    /// <param name="timeoutId">The timeout ID.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe.</param>
    [Experimental("NSBEXP0001")]
    protected async Task CancelTimeout(string timeoutId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(timeoutId);
        var session = GetTimeoutSessionOrThrow(nameof(CancelTimeout));
        _ = await session.Cancel(Entity.Id, timeoutId, cancellationToken).ConfigureAwait(false);
    }

    internal SagaTimeoutSession? TimeoutSession { get; set; }

    SagaTimeoutSession GetTimeoutSessionOrThrow(string api)
    {
        var session = TimeoutSession ?? throw new InvalidOperationException($"'{api}' cannot be used by saga '{GetType().FullName}': the saga is not running in the message processing pipeline of an endpoint.");
        session.ThrowIfUnavailable(api);
        return session;
    }

    void ThrowIfTimeoutManagementUnavailable(string api)
    {
        if (TimeoutSession is null)
        {
            return;
        }

        TimeoutSession.ThrowIfUnavailable(api);
    }

    Task<string?> RequestTimeoutCore<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(IMessageHandlerContext context, TTimeoutMessageType timeoutMessage, DateTimeOffset? at, TimeSpan? within)
    {
        VerifySagaCanHandleTimeout(timeoutMessage);

        var options = new SendOptions();

        if (at is { } dueAt)
        {
            options.DoNotDeliverBefore(dueAt);
        }
        else
        {
            options.DelayDeliveryWith(within!.Value);
        }

        options.RouteToThisEndpoint();

        SetTimeoutHeaders(options);

        string? timeoutId = null;
        var session = TimeoutSession;
        if (session is { IsActive: true })
        {
            timeoutId = CombGuid.Generate().ToString();
            var messageId = CombGuid.Generate().ToString();
            options.SetHeader(SagaTimeoutHeaders.TimeoutId, timeoutId);
            options.SetHeader(SagaTimeoutHeaders.MessageId, messageId);

            var due = at ?? (DateTimeOffset.UtcNow + within!.Value);
            var messageType = typeof(TTimeoutMessageType);
            var headers = new Dictionary<string, string>(options.GetHeaders())
            {
                [Headers.ContentType] = session.Serializer.ContentType,
                [Headers.EnclosedMessageTypes] = session.GetEnclosedMessageTypes(messageType)
            };

            session.Request(new SagaTimeoutRecord(timeoutId, Entity.Id, session.SagaDataType, messageId, 1, messageType.FullName!, due, session.Serializer.ContentType, session.Serializer.Serialize(timeoutMessage!), headers));
        }

        return SendTimeout(context, timeoutMessage, options, timeoutId);
    }

    static async Task<string?> SendTimeout<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(IMessageHandlerContext context, TTimeoutMessageType timeoutMessage, SendOptions options, string? timeoutId)
    {
        await context.Send<TTimeoutMessageType>(timeoutMessage, options).ConfigureAwait(false);
        return timeoutId;
    }

    static SagaTimeout<TTimeoutMessageType> BuildTimeout<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(SagaTimeoutSession session, SagaTimeoutRecord record)
    {
        var payload = (TTimeoutMessageType)session.Serializer.Deserialize(record.Payload, record.ContentType, typeof(TTimeoutMessageType));
        // The baseline is a fresh serialization of the same instance, not the stored bytes, which can legitimately differ in format.
        return new SagaTimeout<TTimeoutMessageType>(record, payload, session.Serializer.Serialize(payload!));
    }

    static SagaTimeout<TTimeoutMessageType> GetOrTrack<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeoutMessageType>(SagaTimeoutSession session, SagaTimeoutRecord record, SagaTimeout<TTimeoutMessageType>? built = null)
    {
        if (session.TryGetTracked(record.TimeoutId, out var existing) && existing is SagaTimeout<TTimeoutMessageType> alreadyTracked)
        {
            return alreadyTracked;
        }

        var timeout = built ?? BuildTimeout<TTimeoutMessageType>(session, record);
        session.Track(timeout);
        return timeout;
    }

    /// <summary>
    /// Sends the <paramref name="message" /> using the bus to the endpoint that caused this saga to start.
    /// </summary>
    [ObsoleteMetadata(ReplacementTypeOrMember = "ReplyToOriginator<T>",
        TreatAsErrorFromVersion = "11",
        RemoveInVersion = "12")]
    [Obsolete("Use 'ReplyToOriginator<T>' instead. Will be treated as an error from version 11.0.0. Will be removed in version 12.0.0.", false)]
    [RequiresUnreferencedCode(MessageOperations.RuntimeTypeRoutingTrimmingMessage)]
    protected Task ReplyToOriginator(IMessageHandlerContext context, object message, IReadOnlyDictionary<string, string>? outgoingHeaders = null)
    {
        var options = BuildReplyToOriginatorOptions(outgoingHeaders);
        return context.Reply(message, options);
    }

    /// <summary>
    /// Sends the typed <paramref name="message" /> using the bus to the endpoint that caused this saga to start.
    /// </summary>
    /// <typeparam name="T">The type used to reply. It determines how the message is routed and the message type header recorded on the message, and can differ from the runtime type of the message instance as long as the instance is assignable to T.</typeparam>
    /// <param name="context">The context of the currently handled message.</param>
    /// <param name="message">The message to send.</param>
    /// <param name="outgoingHeaders">The headers to attach to the outgoing message.</param>
    [OverloadResolutionPriority(-1)]
    protected Task ReplyToOriginator<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] T>(IMessageHandlerContext context, T message, IReadOnlyDictionary<string, string>? outgoingHeaders = null)
    {
        var options = BuildReplyToOriginatorOptions(outgoingHeaders);
        return context.Reply<T>(message, options);
    }

    ReplyOptions BuildReplyToOriginatorOptions(IReadOnlyDictionary<string, string>? outgoingHeaders)
    {
        if (string.IsNullOrEmpty(Entity.Originator))
        {
            throw new Exception("Entity.Originator cannot be null. Perhaps the sender is a SendOnly endpoint.");
        }

        var options = new ReplyOptions();

        foreach (var keyValuePair in outgoingHeaders ?? Enumerable.Empty<KeyValuePair<string, string>>())
        {
            options.OutgoingHeaders.Add(keyValuePair.Key, keyValuePair.Value);
        }

        options.SetDestination(Entity.Originator);
        options.Context.Set(new AttachCorrelationIdBehavior.State { CustomCorrelationId = Entity.OriginalMessageId });

        //until we have metadata we just set this to null to avoid our own saga id being set on outgoing messages since
        //that would cause the saga that started us (if it was a saga) to not be found. When we have metadata available in the future we'll set the correct id and type
        // and get true auto correlation to work between sagas
        options.Context.Set(new PopulateAutoCorrelationHeadersForRepliesBehavior.State
        {
            SagaTypeToUse = null,
            SagaIdToUse = null
        });

        return options;
    }

    /// <summary>
    /// Marks the saga as complete.
    /// This may result in the sagas state being deleted by the persister.
    /// </summary>
    protected void MarkAsComplete() => Completed = true;

    void VerifySagaCanHandleTimeout<TTimeoutMessageType>(TTimeoutMessageType timeoutMessage)
    {
        var canHandleTimeoutMessage = this is IHandleTimeouts<TTimeoutMessageType>;
        if (!canHandleTimeoutMessage)
        {
            var message = $"The type '{GetType().Name}' cannot request timeouts for '{timeoutMessage}' because it does not implement 'IHandleTimeouts<{typeof(TTimeoutMessageType).FullName}>'";
            throw new Exception(message);
        }
    }

    void SetTimeoutHeaders(ExtendableOptions options)
    {
        options.SetHeader(Headers.SagaId, Entity.Id.ToString());
        options.SetHeader(Headers.IsSagaTimeoutMessage, bool.TrueString);
        options.SetHeader(Headers.SagaType, GetType().AssemblyQualifiedName!);
    }
}