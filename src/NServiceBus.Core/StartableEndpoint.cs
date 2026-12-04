namespace NServiceBus;

using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Features;
using Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Settings;
using Transport;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

partial class StartableEndpoint(
    SettingsHolder settings,
    FeatureComponent featureComponent,
    EnvelopeComponent envelopeComponent,
    ReceiveComponent receiveComponent,
    TransportSeam transportSeam,
    PipelineComponent pipelineComponent,
    RecoverabilityComponent recoverabilityComponent,
    HostingComponent hostingComponent,
    SendComponent sendComponent,
    IServiceProvider serviceProvider,
    MessageSession messageSession,
    IAsyncDisposable serviceProviderLease)
{
    public async Task RunInstallers(CancellationToken cancellationToken = default)
    {
        using var _ = LogManager.BeginSlotScope(hostingComponent.Config.EndpointLogSlot);
        await hostingComponent.RunInstallers(serviceProvider, cancellationToken).ConfigureAwait(false);
    }

    public async Task Setup(CancellationToken cancellationToken = default)
    {
        using var _ = LogManager.BeginSlotScope(hostingComponent.Config.EndpointLogSlot);

        // Resolved during setup because the DisposeAsync path runs while the container is being disposed and can no longer resolve services.
        logger = serviceProvider.GetRequiredService<ILogger<StartableEndpoint>>();

        transportInfrastructure = await transportSeam.CreateTransportInfrastructure(serviceProvider, hostingComponent.ShouldRunInstallers(serviceProvider), cancellationToken).ConfigureAwait(false);

        try
        {
            await InitializeComponents(cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable PS0019 // Cleanup runs for cancellation too; the exception is rethrown
        catch (Exception)
#pragma warning restore PS0019
        {
            lifecycle = Lifecycle.ShutdownInitiated;
            messageSession.MarkUnavailable("The endpoint failed to set up, so it cannot send, publish, or subscribe.");
            await ShutdownTransport(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    async Task InitializeComponents(CancellationToken cancellationToken)
    {
        var pipelineCache = pipelineComponent.BuildPipelineCache(serviceProvider);
        var messageOperations = sendComponent.CreateMessageOperations(serviceProvider, pipelineComponent);
        stoppingTokenSource = new CancellationTokenSource();

        messageSession.Initialize(serviceProvider, messageOperations, pipelineCache, stoppingTokenSource.Token);

        var consecutiveFailuresConfig = settings.Get<ConsecutiveFailuresConfiguration>();

        await receiveComponent.Initialize(serviceProvider, recoverabilityComponent, envelopeComponent, messageOperations, pipelineComponent, pipelineCache, transportInfrastructure, consecutiveFailuresConfig, cancellationToken).ConfigureAwait(false);

        AddSendingQueueManifest();
    }

    void AddSendingQueueManifest()
    {
        hostingComponent.Config.AddStartupDiagnosticsSection("Manifest-SendingQueues", transportSeam.QueueBindings.SendingAddresses.ToList(), StartupDiagnosticsJsonContext.Default.ListString);
        hostingComponent.Config.AddStartupDiagnosticsSection("Manifest-ErrorQueue", settings.ErrorQueueAddress(), StartupDiagnosticsJsonContext.Default.String);
    }

    public async Task<RunningEndpointInstance> Start(CancellationToken cancellationToken = default)
    {
        if (endpointInstance is not null)
        {
            return endpointInstance;
        }

        // An uncontended caller must reach the rollback below even with a canceled token; a waiting caller can stop waiting, because the holder cleans up.
        if (!startSemaphore.Wait(0, CancellationToken.None))
        {
            await startSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            if (endpointInstance is not null)
            {
                return endpointInstance;
            }

            if (lifecycle != Lifecycle.NotStarted)
            {
                throw new InvalidOperationException("The endpoint failed to start or was shut down without running, and cannot be started.");
            }

            using var _ = LogManager.BeginSlotScope(hostingComponent.Config.EndpointLogSlot);

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                AppDomain.CurrentDomain.SetPrincipalPolicy(PrincipalPolicy.WindowsPrincipal);
            }

            // Created before anything starts so that a failed start stops the endpoint through the same StopCore sequence as a normal stop.
            var runningInstance = new RunningEndpointInstance(settings, receiveComponent, featureComponent, messageSession, transportInfrastructure, stoppingTokenSource, serviceProviderLease, hostingComponent.Config.EndpointLogSlot);
            lifecycle = Lifecycle.RunningInstanceCreated;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                await featureComponent.StartFeatures(serviceProvider, messageSession, cancellationToken).ConfigureAwait(false);

                await hostingComponent.WriteDiagnosticsFile(cancellationToken).ConfigureAwait(false);

                await receiveComponent.Start(cancellationToken).ConfigureAwait(false);
            }
#pragma warning disable PS0019 // Cleanup runs for cancellation too; the exception is rethrown
            catch (Exception)
#pragma warning restore PS0019
            {
                await StopAfterFailedStart(runningInstance, logger, cancellationToken).ConfigureAwait(false);
                throw;
            }

            // Critical errors raised while starting are held until now, so a critical error action cannot stop the endpoint halfway through its start.
            hostingComponent.SetupCriticalErrors(runningInstance, cancellationToken);

            endpointInstance = runningInstance;
            return endpointInstance;
        }
        finally
        {
            startSemaphore.Release();
        }
    }

    // Once Start has created the running instance, that instance owns shutdown, so this method does nothing.
    public async Task ShutdownWithoutRunning(CancellationToken cancellationToken = default)
    {
        await startSemaphore.WaitAsync(CancellationToken.None).ConfigureAwait(false);

        try
        {
            if (lifecycle != Lifecycle.NotStarted || transportInfrastructure is null)
            {
                return;
            }

            lifecycle = Lifecycle.ShutdownInitiated;
            messageSession.MarkUnavailable(NotStartedReason);

            using var _ = LogManager.BeginSlotScope(hostingComponent.Config.EndpointLogSlot);
            await ShutdownTransport(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            startSemaphore.Release();
        }
    }

    async Task ShutdownTransport(CancellationToken cancellationToken)
    {
        // Both steps run even when the first is canceled, so the transport always gets Shutdown.
        // A canceled step is not reported, because the caller canceled and any original exception stays more relevant.
        try
        {
            await receiveComponent.Stop(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ex.IsCausedBy(cancellationToken))
        {
            LogStoppingReceiversFailed(logger, ex);
        }
        catch (Exception ex) when (ex.IsCausedBy(cancellationToken))
        {
        }

        try
        {
            await transportInfrastructure.Shutdown(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ex.IsCausedBy(cancellationToken))
        {
            LogTransportShutdownFailed(logger, ex);
        }
        catch (Exception ex) when (ex.IsCausedBy(cancellationToken))
        {
        }
    }

    static async Task StopAfterFailedStart(RunningEndpointInstance runningInstance, ILogger logger, CancellationToken cancellationToken)
    {
        // Logs before DisposeAsync, because a self-hosted endpoint disposes the container that owns the logger factory.
        try
        {
            await runningInstance.StopCore(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ex.IsCausedBy(cancellationToken))
        {
            LogStopAfterFailedStartFailed(logger, ex);
        }
        finally
        {
            try
            {
                await runningInstance.DisposeAsync().ConfigureAwait(false);
            }
#pragma warning disable PS0019 // A disposal failure must not replace the start exception
            catch (Exception ex)
#pragma warning restore PS0019
            {
                try
                {
                    LogDisposeAfterFailedStartFailed(logger, ex);
                }
#pragma warning disable PS0019 // The container that owns the logger factory is disposed, and the start exception must reach the caller
                catch (Exception)
#pragma warning restore PS0019
                {
                }
            }
        }
    }

    TransportInfrastructure transportInfrastructure;
    CancellationTokenSource stoppingTokenSource;
    volatile RunningEndpointInstance endpointInstance = null!;
    Lifecycle lifecycle = Lifecycle.NotStarted;
    readonly SemaphoreSlim startSemaphore = new(1, 1);
    ILogger logger = null!;

    internal const string NotStartedReason = "The endpoint was shut down without being started, so it cannot send, publish, or subscribe. This happens when the host only runs installers, for example through AddNServiceBusInstallers(). Register services that send messages only when the host does not run installers.";

    // ShutdownInitiated stays set when Shutdown fails.
    enum Lifecycle
    {
        NotStarted,
        RunningInstanceCreated,
        ShutdownInitiated
    }

    [LoggerMessage(LogLevel.Error, "Stopping the receivers failed.")]
    static partial void LogStoppingReceiversFailed(ILogger logger, Exception exception);

    [LoggerMessage(LogLevel.Error, "Shutdown of the transport infrastructure failed.")]
    static partial void LogTransportShutdownFailed(ILogger logger, Exception exception);

    [LoggerMessage(LogLevel.Error, "Disposing the endpoint after it failed to start failed.")]
    static partial void LogDisposeAfterFailedStartFailed(ILogger logger, Exception exception);

    [LoggerMessage(LogLevel.Error, "Stopping the endpoint after it failed to start failed.")]
    static partial void LogStopAfterFailedStartFailed(ILogger logger, Exception exception);
}