#nullable enable

namespace NServiceBus;

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NServiceBus.Features;
using NServiceBus.ServicePlatform;

partial class UsageReporter(
    ServicePlatformChannel servicePlatformChannel,
    UsageReporterSettings settings,
    UsageReportingMessageCounter usageReportingMessageCounter,
    TimeProvider timeProvider,
    ILogger<UsageReporter> logger
) : FeatureStartupTask, IDisposable
{
    readonly ServicePlatformSender<EndpointUsageReport> usageReportSender = servicePlatformChannel.CreateSender(UsageReportingMessagesJsonContext.Default.EndpointUsageReport);

    protected override Task OnStart(IMessageSession session, CancellationToken cancellationToken = default)
    {
        shutdownTokenSource = new CancellationTokenSource();

        reporterTask = PeriodicallyReportUsageAndSwallowExceptions(shutdownTokenSource.Token);

        return Task.CompletedTask;
    }

    protected override async Task OnStop(IMessageSession session, CancellationToken cancellationToken = default)
    {
        shutdownTokenSource?.Cancel();

        if (reporterTask is not null)
        {
            await reporterTask.ConfigureAwait(false);
        }

        try
        {
            await SnapshotAndSendUsageReportAndSwallowExceptions(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            LogOperationCancelled(logger, ex);
        }

    }

    public void Dispose() => shutdownTokenSource?.Dispose();

    async Task PeriodicallyReportUsageAndSwallowExceptions(CancellationToken cancellationToken)
    {
        LogStartup(logger);

        using var periodicTimer = new PeriodicTimer(settings.ReportingInterval, timeProvider);

        try
        {
            while (await periodicTimer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await SnapshotAndSendUsageReportAndSwallowExceptions(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            LogOperationCancelled(logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Starting usage reporting task.")]
    static partial void LogStartup(ILogger logger);
    [LoggerMessage(Level = LogLevel.Warning, Message = "An error occurred while reporting usage information.")]
    static partial void LogErrorWhileReportingUsage(ILogger logger, Exception ex);
    [LoggerMessage(Level = LogLevel.Debug, Message = "Operation cancelled while reporting usage information. This is expected when the endpoint is shutting down")]
    static partial void LogOperationCancelled(ILogger logger, Exception ex);

    async Task SnapshotAndSendUsageReportAndSwallowExceptions(CancellationToken cancellationToken)
    {
        try
        {
            var currentSnapshot = usageReportingMessageCounter.Count;

            // TODO: Send scope if we're able to determine it (i.e. vhost for RabbitMQ, Catalog/Schema for SQL)
            var message = new EndpointUsageReport
            {
                EndpointName = settings.EndpointName,
                TimeStamp = timeProvider.GetUtcNow(),
                MessagesSuccessfullyProcessed = currentSnapshot - previousSnapshot
            };

            await usageReportSender.Send(message, cancellationToken).ConfigureAwait(false);

            previousSnapshot = currentSnapshot;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogErrorWhileReportingUsage(logger, ex);
        }

    }

    long previousSnapshot = 0;
    CancellationTokenSource? shutdownTokenSource;
    Task? reporterTask;
}
