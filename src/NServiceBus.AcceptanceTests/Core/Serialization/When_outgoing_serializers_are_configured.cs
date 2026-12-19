namespace NServiceBus.AcceptanceTests.Core.Serialization;

using System.IO;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NUnit.Framework;

public class When_outgoing_serializers_are_configured : NServiceBusAcceptanceTest
{
    static readonly string basePath = Path.Combine(TestContext.CurrentContext.TestDirectory, TestContext.CurrentContext.Test.ID);

    [Test]
    public async Task Should_list_them_in_startup_diagnostics()
    {
        if (Directory.Exists(basePath))
        {
            Directory.Delete(basePath, true);
        }

        await Scenario.Define<Context>()
            .WithEndpoint<EndpointWithOutgoingSerializers>()
            .Done(c => c.EndpointsStarted)
            .Run();

        var endpointName = Conventions.EndpointNamingConvention(typeof(EndpointWithOutgoingSerializers));
        var diagnosticContent = await File.ReadAllTextAsync(Path.Combine(basePath, $"{endpointName}-configuration.txt"));
        TestContext.Out.WriteLine(diagnosticContent);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(diagnosticContent, Does.Contain("\"OutgoingSerialization\""));
            Assert.That(diagnosticContent, Does.Contain("\"text/xml\""));
            Assert.That(diagnosticContent, Does.Contain("\"Billing\""));
            Assert.That(diagnosticContent, Does.Contain(typeof(OrderPlaced).FullName));
        }
    }

    class Context : ScenarioContext;

    class EndpointWithOutgoingSerializers : EndpointConfigurationBuilder
    {
        public EndpointWithOutgoingSerializers() =>
            EndpointSetup<DefaultServer>(c =>
                {
                    c.SetDiagnosticsPath(basePath);
                    c.AddOutgoingSerializer<XmlSerializer>().ForDestination("Billing").ForMessageType<OrderPlaced>();
                })
                .EnableStartupDiagnostics();
    }

    public class OrderPlaced : IEvent;
}