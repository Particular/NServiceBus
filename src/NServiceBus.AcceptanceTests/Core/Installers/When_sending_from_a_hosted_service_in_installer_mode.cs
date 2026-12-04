namespace NServiceBus.AcceptanceTests.Core.Installers;

using System;
using System.Threading;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using FakeTransport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;

public class When_sending_from_a_hosted_service_in_installer_mode : NServiceBusAcceptanceTest
{
    const string TransportShutdown = "TransportInfrastructure.Shutdown";

    [Test]
    public async Task Should_throw_a_clear_exception_when_the_host_stops_after_installers()
    {
        var fakeTransport = new FakeTransport();
        var result = new SendResult();

        await RunInstallerHost(fakeTransport, InstallersShutdownBehavior.StopApplication, result);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Exception, Is.InstanceOf<InvalidOperationException>().With.Message.StartsWith("The endpoint was shut down without being started"));
            Assert.That(result.TransportShutDownAtSendTime, Is.True);
        }

        fakeTransport.AssertDidNotStartReceivers();
    }

    [Test]
    public async Task Should_send_and_shut_down_the_transport_when_the_host_stops_when_installers_continue()
    {
        var fakeTransport = new FakeTransport();
        var result = new SendResult();

        await RunInstallerHost(fakeTransport, InstallersShutdownBehavior.Continue, result);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Exception, Is.Null);
            Assert.That(result.TransportShutDownAtSendTime, Is.False, "Should keep the transport while the host continues");
            Assert.That(fakeTransport.StartupSequence, Does.Contain(TransportShutdown), "Should shut down the transport when the host stops");
        }

        fakeTransport.AssertDidNotStartReceivers();
    }

    static Task<InstallerTestContext> RunInstallerHost(FakeTransport fakeTransport, InstallersShutdownBehavior shutdownBehavior, SendResult result)
    {
        var endpointConfiguration = InstallerTestHelpers.CreateEndpointConfiguration(fakeTransport, "EndpointSendingInInstallerMode");

        return Scenario.Define<InstallerTestContext>(endpointConfiguration.RegisterScenarioContext)
            .WithServices(services =>
            {
                services.AddSingleton<IHostApplicationLifetime, FakeHostApplicationLifetime>();
                services.AddNServiceBusEndpoint(endpointConfiguration);
                services.AddNServiceBusInstallers(options => options.ShutdownBehavior = shutdownBehavior);
                services.AddHostedService(provider => new SendingHostedService(provider.GetRequiredService<IMessageSession>(), fakeTransport, result));
            })
            .WithServiceResolve(static (provider, _, token) => provider.RunHostedServices(token))
            .Run();
    }

    class SendResult
    {
        public Exception Exception { get; set; }
        public bool TransportShutDownAtSendTime { get; set; }
    }

    class SendingHostedService(IMessageSession messageSession, FakeTransport fakeTransport, SendResult result) : IHostedService
    {
        public async Task StartAsync(CancellationToken cancellationToken = default)
        {
            result.TransportShutDownAtSendTime = fakeTransport.StartupSequence.Contains(TransportShutdown);

            try
            {
                await messageSession.SendLocal(new SomeMessage(), cancellationToken);
            }
            catch (InvalidOperationException ex)
            {
                result.Exception = ex;
            }
        }

        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    public class SomeMessage : IMessage;
}
