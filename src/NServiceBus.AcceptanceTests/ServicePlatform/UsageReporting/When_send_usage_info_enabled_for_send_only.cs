namespace NServiceBus.AcceptanceTests.ServicePlatform.UsageReporting;

using System;
using NServiceBus.AcceptanceTesting;
using NServiceBus.AcceptanceTests.EndpointTemplates;
using NUnit.Framework;

public class When_send_usage_info_enabled_for_send_only : NServiceBusAcceptanceTest
{
    [Test]
    public void Should_fail_at_start()
    {
        var exception = Assert.ThrowsAsync<InvalidOperationException>(() => Scenario.Define<ScenarioContext>()
            .WithEndpoint<SendOnlyEndpoint>()
            .Done(c => c.EndpointsStarted)
            .Run());

        Assert.That(exception.Message, Does.Contain("Usage reporting is not supported for send-only endpoints"));
    }

    public class SendOnlyEndpoint : EndpointConfigurationBuilder
    {
        public SendOnlyEndpoint() => EndpointSetup<DefaultServer>(endpointConfiguration =>
        {
            endpointConfiguration.SendOnly();
            endpointConfiguration.ReportUsageInformationToServiceControl();
        });
    }
}
