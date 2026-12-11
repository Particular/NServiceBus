#nullable enable

namespace NServiceBus;

using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NServiceBus.Features;
using NServiceBus.ServicePlatform;

class ReportUsageInformationToPlatform : Feature
{
    public ReportUsageInformationToPlatform()
    {
        DependsOn<Features.ServicePlatform>();
        Defaults(settings => settings.SetDefault(ReportingIntervalSettingKey, TimeSpan.FromMinutes(10)));
    }

    protected override void Setup(FeatureConfigurationContext context)
        => context.RegisterStartupTask(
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

    public const string ReportingIntervalSettingKey = "UsageReporting.ReportingInterval";
}
