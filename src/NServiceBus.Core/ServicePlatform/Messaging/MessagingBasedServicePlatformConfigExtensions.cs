#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json;
using NServiceBus.Configuration.AdvancedExtensibility;

/// <summary>
/// Configuration options for messaging based Service Platform connection.
/// </summary>
public static class MessagingBasedServicePlatformConfigExtensions
{
    extension(EndpointConfiguration endpointConfiguration)
    {
        /// <summary>
        /// Set the primary instance queue of the ServiceControl Error instance for this endpoint.
        /// </summary>
        public void ServiceControlErrorInstanceQueue(string queue)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(queue);
            endpointConfiguration.GetSettings().Set(MessagingBasedServicePlatformConnection.ServiceControlQueueSettingKey, queue);
        }

        /// <summary>
        /// Provides the connection details document that ServiceControl serves at <c>/api/connection</c>. Optional entries, such as the
        /// timeout management queue, are read from it. Only string entries of the <c>settings</c> object are used.
        /// </summary>
        [Experimental("NSBEXP0001")]
        public void ServiceControlConnectionDetails(string connectionDetailsJson)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionDetailsJson);

            var details = new Dictionary<string, string>();
            using var document = JsonDocument.Parse(connectionDetailsJson);
            var root = document.RootElement;
            if (root.TryGetProperty("settings", out var settingsElement) && settingsElement.ValueKind == JsonValueKind.Object)
            {
                root = settingsElement;
            }

            foreach (var property in root.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String))
            {
                details[property.Name] = property.Value.GetString()!;
            }

            endpointConfiguration.GetSettings().Set(MessagingBasedServicePlatformConnection.ConnectionDetailsSettingKey, details);
        }
    }
}
