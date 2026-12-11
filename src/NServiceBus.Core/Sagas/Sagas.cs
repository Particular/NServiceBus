namespace NServiceBus.Features;

using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NServiceBus.Unicast.Messages;
using NServiceBus.Sagas;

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
        var controlQueueName = context.Receiving.LocalQueueAddress.BaseAddress + SagaTimeoutHeaders.ControlQueueSuffix;
        // Outbox and TransactionScope make saga storage and dispatch atomic. A shared transport and persistence transaction cannot be detected here.
        bool IsConsistent() => settings.IsFeatureActive<Outbox>() || transactionMode == TransportTransactionMode.TransactionScope;

        context.RegisterStartupTask(sp => new SagaTimeoutStartupTask(timeoutManagement, sagaMetaModel, sp.GetService<ISagaTimeoutStartupCheck>(), IsConsistent(), transactionMode, sp.GetRequiredService<ILogger<SagaTimeoutStartupTask>>()));
        context.Settings.AddStartupDiagnosticsSectionFactory("SagaTimeoutManagement", () => timeoutManagement.CreateDiagnostics(sagaMetaModel, IsConsistent(), settings.IsFeatureActive<ReportSagaTimeoutsToPlatform>(), ReportSagaTimeoutsToPlatform.GetTimeoutManagementQueue(settings), controlQueueName), StartupDiagnosticsJsonContext.Default.SagaTimeoutManagementDiagnostics);

        // Register the Saga related behaviors for incoming messages
        context.Pipeline.Register("InvokeSaga", b => new SagaPersistenceBehavior(b.GetRequiredService<ISagaPersister>(), sagaIdGenerator, sagaMetaModel, b, b.GetRequiredService<PipelineMetrics>(), CreateTimeoutDependencies(b)), "Invokes the saga logic");
        context.Pipeline.Register("AttachSagaDetailsToOutGoingMessage", new AttachSagaDetailsToOutGoingMessageBehavior(), "Makes sure that outgoing messages have saga info attached to them");
    }

    static SagaTimeoutBehaviorDependencies CreateTimeoutDependencies(IServiceProvider builder)
    {
        var management = builder.GetRequiredService<SagaTimeoutManagement>();
        var logger = builder.GetRequiredService<ILogger<SagaTimeoutBehaviorDependencies>>();
        if (!management.PersistenceSupportsTimeoutManagement)
        {
            return new SagaTimeoutBehaviorDependencies(null, management, null, null, null, logger, SagaTimeoutReporter.Disabled);
        }

        var persister = builder.GetService<ISagaTimeoutPersister>() ?? throw new InvalidOperationException($"The saga persistence declares {nameof(StorageType.SagasOptions.SupportsTimeoutManagement)} but did not register an {nameof(ISagaTimeoutPersister)}.");
        return new SagaTimeoutBehaviorDependencies(persister, management, builder.GetService<ISagaTimeoutRouting>(), builder.GetRequiredService<SagaTimeoutSerializer>(), builder.GetRequiredService<MessageMetadataRegistry>(), logger, builder.GetService<SagaTimeoutReporter>() ?? SagaTimeoutReporter.Disabled);
    }
}
