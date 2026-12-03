#nullable enable

namespace NServiceBus;

using System;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Transport;
using Pipeline;

class PipelineMetrics
{
    public const string MeterName = "NServiceBus.Core.Pipeline.Incoming";
    public const string TotalProcessedSuccessfully = "nservicebus.messaging.successes";
    const string TotalFetched = "nservicebus.messaging.fetches";
    const string TotalFailures = "nservicebus.messaging.failures";
    const string MessageHandlerTime = "nservicebus.messaging.handler_time";
    const string CriticalTime = "nservicebus.messaging.critical_time";
    const string ProcessingTime = "nservicebus.messaging.processing_time";
    const string RecoverabilityImmediate = "nservicebus.recoverability.immediate";
    const string RecoverabilityDelayed = "nservicebus.recoverability.delayed";
    const string RecoverabilityError = "nservicebus.recoverability.error";
    const string EnvelopeUnwrapping = "nservicebus.envelope.unwrapped";

    // queueName and discriminator are null for send-only endpoints, which have no receive queue to report.
    public PipelineMetrics(IMeterFactory meterFactory, string? queueName, string? discriminator)
    {
        var meter = meterFactory.Create(MeterName, "0.2.0");
        totalProcessedSuccessfully = meter.CreateCounter<long>(TotalProcessedSuccessfully,
            description: "Total number of messages processed successfully by the endpoint.");
        totalFetched = meter.CreateCounter<long>(TotalFetched,
            description: "Total number of messages fetched from the queue by the endpoint.");
        totalFailures = meter.CreateCounter<long>(TotalFailures,
            description: "Total number of messages processed unsuccessfully by the endpoint.");
        messageHandlerTime = meter.CreateHistogram<double>(MessageHandlerTime, "s",
            "The time in seconds for the execution of the business code.");
        criticalTime = meter.CreateHistogram<double>(CriticalTime, "s",
            "The time in seconds between when the message was sent until processed by the endpoint.");
        processingTime = meter.CreateHistogram<double>(ProcessingTime, "s",
            "The time in seconds between when the message was fetched from the input queue until successfully processed by the endpoint.");
        totalImmediateRetries = meter.CreateCounter<long>(RecoverabilityImmediate,
            description: "Total number of immediate retries requested.");
        totalDelayedRetries = meter.CreateCounter<long>(RecoverabilityDelayed,
            description: "Total number of delayed retries requested.");
        totalSentToErrorQueue = meter.CreateCounter<long>(RecoverabilityError,
            description: "Total number of messages sent to the error queue.");
        totalEnvelopeUnwrapping = meter.CreateCounter<long>(EnvelopeUnwrapping,
            description: "Total number of unwrapping attempts by the endpoint.");

        // queueName and discriminator can be null (e.g., for a send-only endpoint)
        // in such cases we don't want to report these tags
        if (queueName != null)
        {
            DefaultMetricTags.Add(MeterTags.QueueName, queueName);
        }

        if (discriminator != null)
        {
            DefaultMetricTags.Add(MeterTags.EndpointDiscriminator, discriminator);
        }
    }

    public void RecordProcessingTime(ITransportReceiveContext context, TimeSpan elapsed)
    {
        if (!processingTime.Enabled)
        {
            return;
        }

        var tags = DefaultMetricTags;

        // Execution result is to be removed so we don't support overriding it by the user
        tags.Add(MeterTags.ExecutionResult, "success");

        context.PipelineMetricTags.ApplyTags(ref tags, [
            MeterTags.QueueName,
            MeterTags.EndpointDiscriminator,
            MeterTags.MessageType,
            MeterTags.MessageHandlerTypes],
            processingTime.Name);

        processingTime.Record(elapsed.TotalSeconds, tags);
    }

    public void RecordCriticalTimeAndTotalProcessed(ITransportReceiveContext context)
    {
        if (!totalProcessedSuccessfully.Enabled && !criticalTime.Enabled)
        {
            return;
        }

        var tags = DefaultMetricTags;
        // Execution result is to be removed so we don't support overriding it by the user
        tags.Add(MeterTags.ExecutionResult, "success");

        // totalProcessedSuccessfully and criticalTime always share the same tags in this method, so overrides are
        // looked up under criticalTime's instrument name.
        context.PipelineMetricTags.ApplyTags(ref tags, [
            MeterTags.QueueName,
            MeterTags.EndpointDiscriminator,
            MeterTags.MessageType,
            MeterTags.MessageHandlerTypes],
            criticalTime.Name);

        if (totalProcessedSuccessfully.Enabled)
        {
            totalProcessedSuccessfully.Add(1, tags);
        }
        if (criticalTime.Enabled)
        {
            if (context.Message.Headers.TryGetDeliverAt(out var startTime)
                || context.Message.Headers.TryGetTimeSent(out startTime))
            {
                var completedAt = DateTimeOffset.UtcNow;
                var criticalTimeElapsed = completedAt - startTime;

                criticalTime.Record(criticalTimeElapsed.TotalSeconds, tags);
            }
        }
    }

    public void RecordMessageProcessingFailure(PipelineMetricTags pipelineMetricTags, Exception error)
    {
        if (!totalFailures.Enabled)
        {
            return;
        }

        var tags = DefaultMetricTags;
        // Execution result is to be removed so we don't support overriding it by the user
        tags.Add(MeterTags.ExecutionResult, "failure");

        tags.Add(MeterTags.ErrorType, error.GetType().FullName);

        pipelineMetricTags.ApplyTags(ref tags, [
            MeterTags.QueueName,
            MeterTags.EndpointDiscriminator,
            MeterTags.MessageType,
            MeterTags.MessageHandlerTypes,
            MeterTags.ErrorType],
            totalFailures.Name);
        totalFailures.Add(1, tags);

        // the processing and critical time are intentionally not recorded in case of failure
    }

    public void RecordFetchedMessage(PipelineMetricTags pipelineMetricTags)
    {
        if (!totalFetched.Enabled)
        {
            return;
        }

        var tags = DefaultMetricTags;
        pipelineMetricTags.ApplyTags(ref tags, [
            MeterTags.EndpointDiscriminator,
            MeterTags.QueueName,
            MeterTags.MessageType],
            totalFetched.Name);

        totalFetched.Add(1, tags);
    }

    public void RecordSuccessfulMessageHandlerTime(IInvokeHandlerContext context, TimeSpan elapsed)
    {
        if (!messageHandlerTime.Enabled)
        {
            return;
        }

        var tags = DefaultMetricTags;
        // Execution result is to be removed so we don't support overriding it by the user
        tags.Add(MeterTags.ExecutionResult, "success");

        tags.Add(MeterTags.MessageHandlerType, context.MessageHandler.HandlerType.FullName);

        context.PipelineMetricTags.ApplyTags(ref tags, [
            MeterTags.QueueName,
            MeterTags.EndpointDiscriminator,
            MeterTags.MessageType,
            MeterTags.MessageHandlerType],
            messageHandlerTime.Name);
        messageHandlerTime.Record(elapsed.TotalSeconds, tags);
    }

    public void RecordFailedMessageHandlerTime(IInvokeHandlerContext context, TimeSpan elapsed, Exception error)
    {
        if (!messageHandlerTime.Enabled)
        {
            return;
        }

        var tags = DefaultMetricTags;
        // Execution result is to be removed so we don't support overriding it by the user
        tags.Add(MeterTags.ExecutionResult, "failure");

        tags.Add(MeterTags.MessageHandlerType, context.MessageHandler.HandlerType.FullName);
        tags.Add(MeterTags.ErrorType, error.GetType().FullName);

        context.PipelineMetricTags.ApplyTags(ref tags, [
            MeterTags.QueueName,
            MeterTags.EndpointDiscriminator,
            MeterTags.MessageType,
            MeterTags.MessageHandlerType,
            MeterTags.ErrorType],
            messageHandlerTime.Name);
        messageHandlerTime.Record(elapsed.TotalSeconds, tags);
    }

    public void RecordImmediateRetry(IRecoverabilityContext context)
    {
        if (!totalImmediateRetries.Enabled)
        {
            return;
        }

        var tags = DefaultMetricTags;
        tags.Add(MeterTags.ErrorType, context.Exception.GetType().FullName);

        context.PipelineMetricTags.ApplyTags(ref tags, [
            MeterTags.QueueName,
            MeterTags.EndpointDiscriminator,
            MeterTags.MessageType,
            MeterTags.MessageHandlerType,
            MeterTags.ErrorType],
            totalImmediateRetries.Name
            );
        totalImmediateRetries.Add(1, tags);
    }

    public void RecordDelayedRetry(IRecoverabilityContext context)
    {
        if (!totalDelayedRetries.Enabled)
        {
            return;
        }

        var tags = DefaultMetricTags;
        tags.Add(MeterTags.ErrorType, context.Exception.GetType().FullName);

        context.PipelineMetricTags.ApplyTags(ref tags, [
            MeterTags.QueueName,
            MeterTags.EndpointDiscriminator,
            MeterTags.MessageType,
            MeterTags.MessageHandlerType,
            MeterTags.ErrorType],
            totalDelayedRetries.Name);
        totalDelayedRetries.Add(1, tags);
    }

    public void RecordSendToErrorQueue(IRecoverabilityContext context)
    {
        if (!totalSentToErrorQueue.Enabled)
        {
            return;
        }

        var tags = DefaultMetricTags;
        tags.Add(MeterTags.ErrorType, context.Exception.GetType().FullName);

        context.PipelineMetricTags.ApplyTags(ref tags, [
            MeterTags.QueueName,
            MeterTags.EndpointDiscriminator,
            MeterTags.MessageType,
            MeterTags.MessageHandlerType,
            MeterTags.ErrorType],
            totalSentToErrorQueue.Name);
        totalSentToErrorQueue.Add(1, tags);
    }

    public void EnvelopeUnwrappingSucceeded(MessageContext messageContext, IEnvelopeHandler type) => RecordEnvelopeUnwrapping(messageContext, type, true, null);
    public void EnvelopeUnwrappingFailed(MessageContext messageContext, IEnvelopeHandler type, Exception? exception) => RecordEnvelopeUnwrapping(messageContext, type, false, exception);
    void RecordEnvelopeUnwrapping(MessageContext messageContext, IEnvelopeHandler type, bool succeeded, Exception? exception)
    {
        if (!totalEnvelopeUnwrapping.Enabled)
        {
            return;
        }

        var tags = DefaultMetricTags;
        tags.Add(MeterTags.EnvelopeUnwrapperType, type.GetType().FullName);

        if (exception != null)
        {
            tags.Add(MeterTags.ErrorType, exception.GetType().FullName);
        }

        messageContext.MetricTags.ApplyTags(ref tags, [
            MeterTags.QueueName,
            MeterTags.EndpointDiscriminator,
            MeterTags.EnvelopeUnwrapperType,
            MeterTags.ErrorType],
            totalEnvelopeUnwrapping.Name);

        totalEnvelopeUnwrapping.Add(succeeded ? 0 : 1, tags);
    }

    readonly Counter<long> totalProcessedSuccessfully;
    readonly Counter<long> totalFetched;
    readonly Counter<long> totalFailures;
    readonly Histogram<double> messageHandlerTime;
    readonly Histogram<double> criticalTime;
    readonly Histogram<double> processingTime;
    readonly Counter<long> totalImmediateRetries;
    readonly Counter<long> totalDelayedRetries;
    readonly Counter<long> totalSentToErrorQueue;
    readonly Counter<long> totalEnvelopeUnwrapping;

    readonly TagList DefaultMetricTags;
}
