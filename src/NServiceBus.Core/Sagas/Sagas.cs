namespace NServiceBus.Features;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NServiceBus.Sagas;
using NServiceBus.Unicast.Messages;

/// <summary>
/// Used to configure saga.
/// </summary>
public sealed class Sagas : Feature
{
    /// <summary>
    /// Creates a new instance of the saga feature.
    /// </summary>
    public Sagas()
    {
        Enable<SynchronizedStorage>();
        DependsOn<SynchronizedStorage>();
        Prerequisite(context => !context.Settings.GetOrDefault<bool>("Endpoint.SendOnly"), "Sagas are only relevant for endpoints receiving messages.");
        Prerequisite(s => s.Settings.Get<SagaMetadataCollection>().HasMetadata, "No sagas were found. Either enable assembly scanning or manually register sagas using AddSaga<TSaga>().");
    }

    /// <summary>
    /// See <see cref="Feature.Setup" />.
    /// </summary>
    protected override void Setup(FeatureConfigurationContext context)
    {
        var sagaIdGenerator = context.Settings.GetOrDefault<ISagaIdGenerator>() ?? new DefaultSagaIdGenerator();
        var sagaMetaModel = context.Settings.Get<SagaMetadataCollection>();

        var timeoutManagement = SagaTimeoutManagement.Create(context.Settings, context.GetStorageOptions<StorageType.SagasOptions>());
        context.Services.AddSingleton(timeoutManagement);

        var transactionMode = context.Receiving.TransportSeam.TransportDefinition.TransportTransactionMode;
        var settings = context.Settings;
        var routesControlCommands = context.GetStorageOptions<StorageType.SagasOptions>() is not { RoutesTimeoutControlCommands: false };
        var controlQueueName = context.Receiving.LocalQueueAddress.BaseAddress + SagaTimeoutHeaders.ControlQueueSuffix;
        // Outbox and TransactionScope make saga storage and dispatch atomic. A shared transport and persistence transaction cannot be detected here.
        bool IsConsistent() => settings.IsFeatureActive<Outbox>() || transactionMode == TransportTransactionMode.TransactionScope;

        context.RegisterStartupTask(sp => new SagaTimeoutStartupTask(timeoutManagement, sagaMetaModel, sp.GetService<ISagaTimeoutStartupCheck>(), IsConsistent(), transactionMode, sp.GetRequiredService<ILogger<SagaTimeoutStartupTask>>()));
        context.Settings.AddStartupDiagnosticsSectionFactory("SagaTimeoutManagement", () => timeoutManagement.CreateDiagnostics(sagaMetaModel, IsConsistent(), settings.IsFeatureActive<ReportSagaTimeoutsToPlatform>() && ReportSagaTimeoutsToPlatform.GetTimeoutManagementQueue(settings) is not null, ReportSagaTimeoutsToPlatform.GetTimeoutManagementQueue(settings), controlQueueName, routesControlCommands), StartupDiagnosticsJsonContext.Default.SagaTimeoutManagementDiagnostics);

        // Register the Saga related behaviors for incoming messages
        context.Pipeline.Register("InvokeSaga", b => new SagaPersistenceBehavior(b.GetRequiredService<ISagaPersister>(), sagaIdGenerator, sagaMetaModel, b, b.GetRequiredService<PipelineMetrics>(), SagaTimeoutBehaviorDependencies.Create(b)), "Invokes the saga logic");
        if (timeoutManagement.PersistenceSupportsTimeoutManagement)
        {
            // Rejects control messages on the main queue and other messages on the control queue, and applies the control commands when the control receiver exists.
            context.Pipeline.Register("SagaTimeoutControl", sp => new SagaTimeoutControlBehavior(
                sp.GetRequiredService<ISagaPersister>(),
                SagaTimeoutBehaviorDependencies.Create(sp),
                sagaMetaModel,
                sp.GetRequiredService<SagaTimeoutSerializer>(),
                sp.GetRequiredService<MessageMetadataRegistry>(),
                sp.GetService<ISagaTimeoutRouting>(),
                sp.GetService<SagaTimeoutControlReceiverInfo>()?.ReceiverName), "Applies saga timeout control commands and rejects control messages on the wrong queue");
        }

        context.Pipeline.Register("AttachSagaDetailsToOutGoingMessage", new AttachSagaDetailsToOutGoingMessageBehavior(), "Makes sure that outgoing messages have saga info attached to them");
    }
}
