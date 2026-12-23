namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Features;
using Logging;
using MessageInterfaces;
using Microsoft.Extensions.DependencyInjection;
using Pipeline;
using Settings;
using Support;
using Unicast.Messages;

class EndpointCreator
{
    EndpointCreator(SettingsHolder settings, HostingComponent.Configuration hostingConfiguration, Conventions conventions)
    {
        this.settings = settings;
        this.hostingConfiguration = hostingConfiguration;
        this.conventions = conventions;
    }

    public static EndpointCreator Create(EndpointConfiguration endpointConfiguration, IServiceCollection serviceCollection)
    {
        var settings = endpointConfiguration.Settings;
        settings.PreventReuse();

        var endpointLogSlot = settings.Get<HostingComponent.Settings>().GetOrCreateEndpointLogSlot();
        using var _ = LogManager.BeginSlotScope(endpointLogSlot);

        var assemblyScanningConfiguration = settings.Get<AssemblyScanningComponent.Configuration>();
        var assemblyScanningComponent = AssemblyScanningComponent.Initialize(assemblyScanningConfiguration, settings);

        assemblyScanningConfiguration.SetDefaultAvailableTypes(assemblyScanningComponent.AvailableTypes);

        endpointConfiguration.FinalizeConfiguration(assemblyScanningComponent.AvailableTypes);

        var persistenceSettings = settings.GetOrCreate<PersistenceComponent.Settings>();
        var persistenceComponent = new PersistenceComponent(persistenceSettings);

        var persistenceConfiguration = persistenceComponent.Initialize(settings);

        var availableTypes = assemblyScanningComponent.AvailableTypes.Where(t => !t.IsAbstract && !t.IsInterface).ToList();

        var installerSettings = settings.Get<InstallerComponent.Settings>();

        if (RuntimeEnvironment.IsReflectionEnabled)
        {
            installerSettings.AddScannedInstallers(availableTypes);
        }

        var installerComponent = new InstallerComponent(installerSettings);

        installerComponent.Initialize(settings);

        var hostingConfiguration = HostingComponent.PrepareConfiguration(settings.Get<HostingComponent.Settings>(), availableTypes, persistenceConfiguration, installerComponent, serviceCollection);

        var endpointCreator = new EndpointCreator(settings, hostingConfiguration, settings.Get<Conventions>());
        endpointCreator.Configure();

        return endpointCreator;
    }

    void Configure()
    {
        var receiveSettings = settings.Get<ReceiveComponent.Settings>();

        if (RuntimeEnvironment.IsReflectionEnabled)
        {
            if (RuntimeFeature.IsDynamicCodeSupported)
            {
                receiveSettings.MessageHandlerRegistry.AddScannedHandlers(hostingConfiguration.AvailableTypes);
            }
        }

        ConfigureMessageTypes(receiveSettings.MessageHandlerRegistry.GetMessageTypes());

        var pipelineSettings = settings.Get<PipelineSettings>();

        var services = hostingConfiguration.Services;
        services.AddSingleton<IReadOnlySettings>(settings);

        var endpointLogSlot = hostingConfiguration.EndpointLogSlot;
        services.AddSingleton(new EndpointLoggingScope
        {
            EndpointName = endpointLogSlot.EndpointName,
            EndpointIdentifier = endpointLogSlot.EndpointIdentifier,
            Slot = endpointLogSlot
        });

        // Logging is a global service concern
        var loggingConfig = LogManager.GetLoggingConfiguration();
        var globalServices = services.Unwrap();
        globalServices.AddLogging(builder =>
        {
            // Only register default providers if no external logging factory is configured
            // (e.g., via LogManager.UseFactory(new ExtensionsLoggerFactory(...)))
            if (loggingConfig is not null)
            {
                builder.AddNServiceBusLoggingProviders(loggingConfig.LoggingDirectory, loggingConfig.MicrosoftLogLevel);
            }
        });

        // Creating the logger factory first makes MS DI dispose it after the unregisterer, so the slot is gone before the factory.
        services.AddSingleton(sp =>
        {
            _ = sp.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>();
            return new SlotUnregisterer(endpointLogSlot);
        });

        var featureSettings = settings.Get<FeatureComponent.Settings>();

        // This needs to happen here to make sure that features enabled state is present in settings so both
        // IWantToRunBeforeConfigurationIsFinalized implementations and transports can check access it
        if (RuntimeEnvironment.IsReflectionEnabled)
        {
            featureSettings.AddScannedTypes(hostingConfiguration.AvailableTypes);
        }

        transportSeam = TransportSeam.Create(settings.Get<TransportSeam.Settings>(), hostingConfiguration);

        var receiveConfiguration = ReceiveComponent.PrepareConfiguration(
            settings.Get<ReceiveComponent.Settings>(),
            transportSeam);

        var routingConfiguration = RoutingComponent.Configure(settings.Get<RoutingComponent.Settings>());

        recoverabilityComponent = new RecoverabilityComponent(settings);

        var sagaSettings = settings.Get<SagaComponent.Settings>();

        if (RuntimeEnvironment.IsReflectionEnabled)
        {
            if (RuntimeFeature.IsDynamicCodeSupported)
            {
                sagaSettings.AddDiscoveredSagas(hostingConfiguration.AvailableTypes);
            }
        }

        SagaComponent.Configure(sagaSettings, hostingConfiguration.PersistenceConfiguration);

        featureComponent = new FeatureComponent(featureSettings);
        var featureConfigurationContext = new FeatureConfigurationContext(settings, services, pipelineSettings, routingConfiguration, receiveConfiguration, hostingConfiguration.PersistenceConfiguration);
        featureComponent.Initialize(featureConfigurationContext, settings);

        hostingConfiguration.PersistenceConfiguration.AssertSagaAndOutboxUseSamePersistence();

        recoverabilityComponent.Initialize(
            receiveConfiguration,
            hostingConfiguration,
            transportSeam,
            pipelineSettings);

        var routingComponent = RoutingComponent.Initialize(
            routingConfiguration,
            receiveConfiguration,
            settings.Get<Conventions>(),
            pipelineSettings,
            hostingConfiguration);

        sendComponent = SendComponent.Initialize(pipelineSettings, hostingConfiguration, routingComponent, settings.Get<IMessageMapper>());

        envelopeComponent = new EnvelopeComponent(settings.Get<EnvelopeComponent.Settings>());

        receiveComponent = ReceiveComponent.Configure(
            receiveConfiguration,
            settings.ErrorQueueAddress(),
            hostingConfiguration,
            pipelineSettings);
        receiveComponent.AddManifest(hostingConfiguration, settings);

        pipelineComponent = PipelineComponent.Initialize(pipelineSettings, hostingConfiguration, receiveConfiguration);

        // The settings can only be locked after initializing the feature component since it uses the settings to store & share feature state.
        // As well as all the other components have been initialized
        settings.PreventChanges();

        // The pipeline settings can be locked after the endpoint is configured. It prevents end users from modyfing pipeline after an endpoint has started.
        pipelineSettings.PreventChanges();

        settings.AddStartupDiagnosticsSection("Endpoint",
            new EndpointDiagnostics
            {
                Name = settings.EndpointName(),
                SendOnly = settings.Get<bool>("Endpoint.SendOnly"),
                NServiceBusVersion = VersionInformation.MajorMinorPatch
            },
            StartupDiagnosticsJsonContext.Default.EndpointDiagnostics
        );

        // Make Metrics a first class citizen in Core by enabling once and for all them when creating the endpoint
        _ = services.AddMetrics();

        hostingComponent = HostingComponent.Initialize(hostingConfiguration);
        MessageSession = new MessageSession(hostingConfiguration.EndpointLogSlot);
    }

    void ConfigureMessageTypes(IEnumerable<Type> messageTypesHandled)
    {
        var allowDynamicTypeLoading = settings.IsDynamicTypeLoadingEnabled() && RuntimeEnvironment.IsReflectionEnabled;
        var messageMetadataRegistry = settings.GetOrCreate<MessageMetadataRegistry>();
        messageMetadataRegistry.Initialize(conventions.IsMessageType, allowDynamicTypeLoading);

        if (RuntimeEnvironment.IsReflectionEnabled)
        {
            messageMetadataRegistry.RegisterMessageTypes(hostingConfiguration.AvailableTypes);
        }

        messageMetadataRegistry.RegisterMessageTypesBypassingChecks(messageTypesHandled);

        var foundMessages = messageMetadataRegistry.GetAllMessages();

        settings.AddStartupDiagnosticsSection("Messages", new MessagesDiagnostics
        {
            CustomConventionUsed = conventions.CustomMessageTypeConventionUsed,
            MessageConventions = conventions.RegisteredConventions,
            NumberOfMessagesFoundAtStartup = foundMessages.Length,
            Messages = foundMessages.Select(m => m.MessageType.FullName).ToArray(),
            AllowDynamicTypeLoading = allowDynamicTypeLoading
        }, StartupDiagnosticsJsonContext.Default.MessagesDiagnostics);
    }

    internal StartableEndpoint CreateStartableEndpoint(IServiceProvider serviceProvider, string containerType, IAsyncDisposable serviceProviderLease)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(containerType);
        ArgumentNullException.ThrowIfNull(serviceProviderLease);

        hostingConfiguration.AddStartupDiagnosticsSection("Container", new ContainerDiagnostics { Type = containerType }, StartupDiagnosticsJsonContext.Default.ContainerDiagnostics);

        return new StartableEndpoint(settings,
            featureComponent,
            envelopeComponent,
            receiveComponent,
            transportSeam,
            pipelineComponent,
            recoverabilityComponent,
            hostingComponent,
            sendComponent,
            serviceProvider,
            MessageSession,
            serviceProviderLease);
    }

    internal MessageSession MessageSession { get; private set; }
    internal LogSlot EndpointLogSlot => hostingConfiguration.EndpointLogSlot;

    PipelineComponent pipelineComponent;
    FeatureComponent featureComponent;
    ReceiveComponent receiveComponent;
    RecoverabilityComponent recoverabilityComponent;
    SendComponent sendComponent;
    TransportSeam transportSeam;
    HostingComponent hostingComponent;
    EnvelopeComponent envelopeComponent;

    readonly SettingsHolder settings;
    readonly HostingComponent.Configuration hostingConfiguration;
    readonly Conventions conventions;
}