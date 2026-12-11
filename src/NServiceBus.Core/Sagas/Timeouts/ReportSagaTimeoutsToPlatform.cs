#nullable enable

namespace NServiceBus;

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Configuration.AdvancedExtensibility;
using Features;
using Hosting;
using Microsoft.Extensions.DependencyInjection;
using Sagas;
using ServicePlatform;
using Unicast.Messages;
using Settings;
using Transport;

sealed class ReportSagaTimeoutsToPlatform : Feature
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
        var baseAddress = context.Receiving.LocalQueueAddress.BaseAddress;
        var endpointName = settings.EndpointName();

        context.Services.AddSingleton(sp =>
        {
            var channel = sp.GetRequiredService<ServicePlatformConnection>().PrimaryInstance.ForQueue(queue);
            var controlQueue = sp.GetRequiredService<ITransportAddressResolver>().ToTransportAddress(new QueueAddress(baseAddress + SagaTimeoutHeaders.ControlQueueSuffix));
            return new SagaTimeoutReporter(channel, endpointName, sp.GetRequiredService<HostInformation>().HostId, controlQueue, queue);
        });

        context.Receiving.AddMainPipelineReceiver(ControlReceiverName, new QueueAddress(baseAddress + SagaTimeoutHeaders.ControlQueueSuffix), new PushRuntimeSettings(1));
        context.Pipeline.Register("SagaTimeoutControl", sp => new SagaTimeoutControlBehavior(
            sp.GetRequiredService<ISagaPersister>(),
            SagaTimeoutBehaviorDependencies.Create(sp),
            settings.Get<SagaMetadataCollection>(),
            sp.GetRequiredService<SagaTimeoutSerializer>(),
            sp.GetRequiredService<MessageMetadataRegistry>(),
            sp.GetService<ISagaTimeoutRouting>(),
            ControlReceiverName), "Applies saga timeout control commands and rejects control messages on the wrong queue");

        context.RegisterStartupTask(sp => new AnnounceEndpointTask(sp.GetRequiredService<SagaTimeoutReporter>()));
    }

    public static string GetTimeoutManagementQueue(IReadOnlySettings settings) =>
        settings.GetOrDefault<string>(TimeoutManagementQueueKey)
        ?? $"{settings.Get<string>(MessagingBasedServicePlatformConnection.ServiceControlQueueSettingKey)}.timeouts";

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
