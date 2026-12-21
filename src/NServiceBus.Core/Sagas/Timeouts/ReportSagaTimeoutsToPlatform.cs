#nullable enable

namespace NServiceBus;

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Configuration.AdvancedExtensibility;
using Features;
using Hosting;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ServicePlatform;
using Settings;
using Transport;

sealed partial class ReportSagaTimeoutsToPlatform : Feature
{
    public const string ControlReceiverName = "SagaTimeoutControl";
    public const string TimeoutManagementQueueKey = "SagaTimeouts.TimeoutManagementQueue";

    public ReportSagaTimeoutsToPlatform()
    {
        DependsOn<Features.ServicePlatform>();
        DependsOn<Features.Sagas>();
    }

    protected override void Setup(FeatureConfigurationContext context)
    {
        if (context.GetStorageOptions<StorageType.SagasOptions>() is not { SupportsTimeoutManagement: true })
        {
            throw new InvalidOperationException("Reporting saga timeouts to ServiceControl requires a saga persistence that supports timeout management.");
        }

        var settings = context.Settings;
        var queue = GetTimeoutManagementQueue(settings);
        if (queue is null)
        {
            context.RegisterStartupTask(sp => new WarnTask(sp.GetRequiredService<ILogger<ReportSagaTimeoutsToPlatform>>(), static logger => LogMissingTimeoutManagementQueue(logger)));
            return;
        }

        var baseAddress = context.Receiving.LocalQueueAddress.BaseAddress;
        var endpointName = settings.EndpointName();
        var routesControlCommands = context.GetStorageOptions<StorageType.SagasOptions>() is not { RoutesTimeoutControlCommands: false };

        context.Services.AddSingleton(sp =>
        {
            var channel = sp.GetRequiredService<ServicePlatformConnection>().PrimaryInstance.ForQueue(queue);
            var controlQueue = sp.GetRequiredService<ITransportAddressResolver>().ToTransportAddress(new QueueAddress(baseAddress + SagaTimeoutHeaders.ControlQueueSuffix));
            return new SagaTimeoutReporter(channel, endpointName, sp.GetRequiredService<HostInformation>().HostId, controlQueue, queue, routesControlCommands);
        });

        if (!routesControlCommands)
        {
            context.RegisterStartupTask(sp => new WarnTask(sp.GetRequiredService<ILogger<ReportSagaTimeoutsToPlatform>>(), static logger => LogControlCommandsNotRouted(logger)));
        }
        else
        {
            context.Receiving.AddMainPipelineReceiver(ControlReceiverName, new QueueAddress(baseAddress + SagaTimeoutHeaders.ControlQueueSuffix), new PushRuntimeSettings(1));
            context.Services.AddSingleton(new SagaTimeoutControlReceiverInfo(ControlReceiverName));
        }

        context.RegisterStartupTask(sp => new AnnounceEndpointTask(sp.GetRequiredService<SagaTimeoutReporter>()));
    }

    /// <summary>
    /// The queue set with <c>ReportSagaTimeoutsToServiceControl</c>, otherwise the <c>TimeoutManagementQueue</c> entry of the connection details. Null when neither exists.
    /// </summary>
    public static string? GetTimeoutManagementQueue(IReadOnlySettings settings) =>
        settings.GetOrDefault<string>(TimeoutManagementQueueKey)
        ?? settings.GetOrDefault<Dictionary<string, string>>(MessagingBasedServicePlatformConnection.ConnectionDetailsSettingKey)?.GetValueOrDefault(ConnectionDetailsKey);

    public const string ConnectionDetailsKey = "TimeoutManagementQueue";

    sealed class WarnTask(ILogger<ReportSagaTimeoutsToPlatform> logger, Action<ILogger<ReportSagaTimeoutsToPlatform>> warn) : FeatureStartupTask
    {
        protected override Task OnStart(IMessageSession session, CancellationToken cancellationToken = default)
        {
            warn(logger);
            return Task.CompletedTask;
        }

        protected override Task OnStop(IMessageSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Saga timeouts are not reported to ServiceControl because the connection details do not contain a 'TimeoutManagementQueue' entry and no queue was passed to 'ReportSagaTimeoutsToServiceControl'. Upgrade ServiceControl to a version that supports saga timeout management or pass the queue explicitly.")]
    static partial void LogMissingTimeoutManagementQueue(ILogger logger);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "The saga persistence cannot route timeout control commands to the storage of a saga. Saga timeouts are reported to ServiceControl, but the control queue is not started and timeouts cannot be changed from ServiceControl.")]
    static partial void LogControlCommandsNotRouted(ILogger logger);

    sealed class AnnounceEndpointTask(SagaTimeoutReporter reporter) : FeatureStartupTask
    {
        protected override Task OnStart(IMessageSession session, CancellationToken cancellationToken = default) => reporter.ReportEndpointStarted(cancellationToken);

        protected override Task OnStop(IMessageSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}

/// <summary>
/// Saga timeout reporting configuration extensions.
/// </summary>
public static class SagaTimeoutReportingConfigurationExtensions
{
    /// <summary>
    /// Reports every saga timeout change to the timeout management queue of ServiceControl and accepts timeout commands on the control queue.
    /// Requires a saga persistence that supports timeout management and a ServiceControl version that supports saga timeout management.
    /// </summary>
    /// <param name="endpointConfiguration">The endpoint configuration.</param>
    /// <param name="timeoutManagementQueue">The timeout management queue of ServiceControl. Defaults to the ServiceControl error instance queue with a <c>.timeouts</c> suffix.</param>
    [Experimental("NSBEXP0001")]
    public static void ReportSagaTimeoutsToServiceControl(this EndpointConfiguration endpointConfiguration, string? timeoutManagementQueue = null)
    {
        ArgumentNullException.ThrowIfNull(endpointConfiguration);
        if (timeoutManagementQueue is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(timeoutManagementQueue);
            endpointConfiguration.GetSettings().Set(ReportSagaTimeoutsToPlatform.TimeoutManagementQueueKey, timeoutManagementQueue);
        }

        endpointConfiguration.EnableFeature<ReportSagaTimeoutsToPlatform>();
    }
}

/// <summary>
/// Registered when the endpoint has a control receiver for saga timeout commands.
/// </summary>
sealed record SagaTimeoutControlReceiverInfo(string ReceiverName);
