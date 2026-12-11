#nullable enable

namespace NServiceBus;

using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Pipeline;
using Sagas;
using Unicast.Messages;

/// <summary>
/// What <see cref="SagaPersistenceBehavior"/> needs for saga timeout management. The persister is null when the saga persistence does not support it.
/// </summary>
sealed partial class SagaTimeoutBehaviorDependencies(
    ISagaTimeoutPersister? persister,
    SagaTimeoutManagement management,
    ISagaTimeoutRouting? routing,
    SagaTimeoutSerializer? serializer,
    MessageMetadataRegistry? messageMetadataRegistry,
    ILogger<SagaTimeoutBehaviorDependencies> logger,
    SagaTimeoutReporter reporter)
{
    public SagaTimeoutReporter Reporter { get; } = reporter;

    /// <summary>
    /// Runs the firing check for a timeout message and attaches the timeout session to the saga.
    /// </summary>
    public async Task<Preparation> Prepare(SagaMetadata metadata, Saga saga, IInvokeHandlerContext context, bool isTimeoutMessage, bool sagaNotFound, bool sagaIsNew)
    {
        if (sagaNotFound)
        {
            return new Preparation(false, null);
        }

        if (persister is null)
        {
            saga.TimeoutSession = SagaTimeoutSession.CreateUnavailable(metadata.SagaType, "the saga persistence does not support timeout management");
            return new Preparation(false, null);
        }

        SagaTimeoutRecord? firedTimeout = null;
        if (isTimeoutMessage && context.Headers.TryGetValue(SagaTimeoutHeaders.TimeoutId, out var timeoutId) && context.Headers.TryGetValue(SagaTimeoutHeaders.MessageId, out var timeoutMessageId))
        {
            firedTimeout = await persister.Get(metadata.SagaEntityType, saga.Entity.Id, timeoutId, context.SynchronizedStorageSession, context.Extensions, context.CancellationToken).ConfigureAwait(false);

            if (firedTimeout is null)
            {
                LogTimeoutNoLongerExists(context.MessageId, metadata.SagaType.FullName, timeoutId);
                return new Preparation(true, null);
            }

            if (firedTimeout.MessageId != timeoutMessageId)
            {
                LogStaleTimeoutMessage(context.MessageId, metadata.SagaType.FullName, timeoutId);
                return new Preparation(true, null);
            }
        }

        var session = CreateSession(metadata, context, sagaIsNew, firedTimeout);
        saga.TimeoutSession = session;
        return new Preparation(false, session);
    }

    SagaTimeoutSession CreateSession(SagaMetadata metadata, IInvokeHandlerContext context, bool sagaIsNew, SagaTimeoutRecord? firedTimeout)
    {
        var reason = management.GetUnavailableReason(metadata.SagaType, metadata.SagaEntityType);
        if (reason is null)
        {
            return SagaTimeoutSession.CreateActive(metadata.SagaType, metadata.SagaEntityType, persister!, routing, serializer!, messageMetadataRegistry!, context.SynchronizedStorageSession, context.Extensions, sagaIsNew, firedTimeout);
        }

        // A saga that opted out keeps firing the timeouts that were stored before it opted out.
        return firedTimeout is null
            ? SagaTimeoutSession.CreateUnavailable(metadata.SagaType, reason)
            : SagaTimeoutSession.CreateFiringOnly(metadata.SagaType, metadata.SagaEntityType, reason, persister!, context.SynchronizedStorageSession, context.Extensions, firedTimeout);
    }

    public readonly record struct Preparation(bool Skip, SagaTimeoutSession? Session);

    [LoggerMessage(LogLevel.Information, "Ignoring timeout message {MessageId} of saga '{SagaType}' because timeout '{TimeoutId}' no longer exists. It was canceled or already fired.")]
    partial void LogTimeoutNoLongerExists(string messageId, string? sagaType, string timeoutId);

    [LoggerMessage(LogLevel.Information, "Ignoring stale timeout message {MessageId} of saga '{SagaType}' because timeout '{TimeoutId}' was rescheduled.")]
    partial void LogStaleTimeoutMessage(string messageId, string? sagaType, string timeoutId);
}
