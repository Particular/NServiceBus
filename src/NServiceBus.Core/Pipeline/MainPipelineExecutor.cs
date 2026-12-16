#nullable enable

namespace NServiceBus;

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Pipeline;
using Transport;

class MainPipelineExecutor(
    IServiceProvider rootBuilder,
    IPipelineCache pipelineCache,
    MessageOperations messageOperations,
    INotificationSubscriptions<ReceivePipelineCompleted> receivePipelineNotification,
    IPipeline<ITransportReceiveContext> receivePipeline,
    IActivityFactory activityFactory,
    PipelineMetrics pipelineMetrics,
    EnvelopeUnwrapper envelopeUnwrapper)
    : IPipelineExecutor
{
    public async Task Invoke(MessageContext messageContext, CancellationToken cancellationToken = default)
    {
        var pipelineStartedAt = DateTimeOffset.UtcNow;

        var childScope = rootBuilder.CreateAsyncScope();
        await using (childScope.ConfigureAwait(false))
        {
            using var incomingMessageHandle = envelopeUnwrapper.UnwrapEnvelope(messageContext);
            IncomingMessage message = incomingMessageHandle;

            using var activity = LegacyTransportParentSpan.TryGet(messageContext.Extensions, out var transportActivity) // removed in v11, see obsoletes-v10.cs
                ? activityFactory.LegacyStartIncomingPipelineActivity(message, transportActivity)
                : activityFactory.StartIncomingPipelineActivity(message, messageContext.ReceiveAddress);

            var metricTags = messageContext.MetricTags;

            //This needs to happen after envelope unwrapping to ensure the proper value of the EnclosedMessageTypes header
            using var activeMessageScope = pipelineMetrics.TrackMessageProcessing(metricTags, message);

            var transportReceiveContext = new TransportReceiveContext(
                childScope.ServiceProvider,
                messageOperations,
                pipelineCache,
                message,
                messageContext.TransportTransaction,
                messageContext.Extensions,
                cancellationToken);

            if (activity != null)
            {
                transportReceiveContext.SetIncomingPipelineActivity(activity);
            }

            try
            {

                await receivePipeline.Invoke(transportReceiveContext).ConfigureAwait(false);
                pipelineMetrics.RecordProcessingAttempt(metricTags);
                LegacyStatus.SetOk(activity); // removed in v11, see obsoletes-v10.cs
            }
#pragma warning disable PS0019 // Do not catch Exception without considering OperationCanceledException - enriching and rethrowing
            catch (Exception ex)
#pragma warning restore PS0019 // Do not catch Exception without considering OperationCanceledException
            {
                activityFactory.RecordError(activity, ex, transportReceiveContext.Extensions, transportReceiveContext.CancellationToken);
                ex.Data["Message ID"] = message.MessageId;

                if (message.NativeMessageId != message.MessageId)
                {
                    ex.Data["Transport message ID"] = message.NativeMessageId;
                }

                ex.Data["Pipeline canceled"] = transportReceiveContext.CancellationToken.IsCancellationRequested;

                pipelineMetrics.RecordProcessingAttempt(metricTags, ex);

                // The guard keeps a canceled attempt out of the v10 failures counter. With the v11 switch on,
                // totalFailures is null and the call does nothing, so the guard has no effect.
                // See https://github.com/Particular/NServiceBus/pull/8057
                if (!ex.IsCausedBy(transportReceiveContext.CancellationToken))
                {
                    pipelineMetrics.RecordMessageProcessingFailure(metricTags, ex); // pre-v11 counter, removed in v11, see obsoletes-v10.cs
                }
                throw;
            }
            finally
            {
                pipelineMetrics.RecordFetchedMessage(metricTags); // pre-v11 counter, removed in v11, see obsoletes-v10.cs
            }

            var completedAt = DateTimeOffset.UtcNow;
            await receivePipelineNotification.Raise(new ReceivePipelineCompleted(message, pipelineStartedAt, completedAt), cancellationToken).ConfigureAwait(false);
        }
    }
}