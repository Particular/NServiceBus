#nullable enable

namespace NServiceBus;

using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NServiceBus.Features;
using NServiceBus.ServicePlatform;
using NServiceBus.Settings;

class ReportUsageInformationToPlatform : Feature
{
    public ReportUsageInformationToPlatform()
    {
        DependsOn<Features.ServicePlatform>();
        Defaults(settings => settings.SetDefault(ReportingIntervalSettingKey, TimeSpan.FromMinutes(10)));
    }

    protected override void Setup(FeatureConfigurationContext context)
    {
        ThrowIfSendOnlyEndpoint(context.Settings);

        context.RegisterStartupTask(
            serviceProvider =>
            {
                var servicePlatform = serviceProvider.GetRequiredService<ServicePlatformConnection>();

                var settings = new UsageReporterSettings
                {
                    EndpointName = context.Settings.EndpointName(),
                    ReportingInterval = context.Settings.Get<TimeSpan>(ReportingIntervalSettingKey)
                };

                var logger = serviceProvider.GetRequiredService<ILogger<UsageReporter>>();

                var usageReportingMessageCounter = serviceProvider.GetRequiredService<UsageReportingMessageCounter>();

                return new UsageReporter(servicePlatform.PrimaryInstance, settings, usageReportingMessageCounter, TimeProvider.System, logger);
            }
        );
    }

    static void ThrowIfSendOnlyEndpoint(IReadOnlySettings settings)
    {
        if (settings.GetOrDefault<bool>("Endpoint.SendOnly"))
        {
            throw new InvalidOperationException("Usage reporting is not supported for send-only endpoints. Usage reporting counts the messages that an endpoint processes, and a send-only endpoint does not process messages. Remove the 'endpointConfiguration.ReportUsageInformationToServiceControl()' configuration or the 'endpointConfiguration.SendOnly()' configuration.");
        }
    }

    public const string ReportingIntervalSettingKey = "UsageReporting.ReportingInterval";
}
