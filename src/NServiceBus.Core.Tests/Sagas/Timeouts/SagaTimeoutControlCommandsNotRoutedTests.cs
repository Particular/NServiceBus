#nullable enable

namespace NServiceBus.Core.Tests.Sagas.Timeouts;

#pragma warning disable CS0618 // The test starts a self-hosted endpoint to observe the startup behavior

using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using NServiceBus.Persistence;
using NUnit.Framework;

/// <summary>
/// A persistence that picks storage per message and cannot route control commands declares it. Core then reports events without a control queue and starts no control receiver.
/// </summary>
[TestFixture]
public class SagaTimeoutControlCommandsNotRoutedTests
{
    [Test]
    public async Task Should_report_without_a_control_queue_and_start_no_control_receiver()
    {
        var directory = Path.Combine(Path.GetTempPath(), "saga-timeouts-no-routing", Guid.NewGuid().ToString("N"));
        try
        {
            var configuration = new EndpointConfiguration("NoRoutingEndpoint");
            configuration.UseSerialization<SystemJsonSerializer>();
            configuration.AssemblyScanner().Disable = true;
            configuration.AddSaga<NoRoutingSaga>();
            configuration.UseTransport(new LearningTransport { StorageDirectory = Path.Combine(directory, "transport") });
            configuration.UsePersistence<NoRoutingPersistence>();
            configuration.ReportSagaTimeoutsToServiceControl("timeouts-queue");
            configuration.EnableInstallers();

            var endpoint = await Endpoint.Start(configuration);
            await endpoint.Stop();

            var transportDirectory = Path.Combine(directory, "transport");
            Assert.That(Directory.Exists(Path.Combine(transportDirectory, "NoRoutingEndpoint.control")), Is.False, "No control queue is created");

            var started = Directory.EnumerateFiles(Path.Combine(transportDirectory, "timeouts-queue"), "*.*", SearchOption.AllDirectories)
                .Select(File.ReadAllText)
                .Select(content => content.Contains("endpointName") ? JsonNode.Parse(content[content.IndexOf('{')..])!.AsObject() : null)
                .First(body => body is not null)!;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(started["endpointName"]!.GetValue<string>(), Is.EqualTo("NoRoutingEndpoint"));
                Assert.That(started["controlCommands"]!.GetValue<bool>(), Is.False);
            }
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    sealed class NoRoutingPersistence : PersistenceDefinition, IPersistenceDefinitionFactory<NoRoutingPersistence>
    {
        NoRoutingPersistence() => Supports<StorageType.Sagas, NServiceBus.Features.LearningSagaPersistence>(new StorageType.SagasOptions { SupportsTimeoutManagement = true, RoutesTimeoutControlCommands = false });

        static NoRoutingPersistence IPersistenceDefinitionFactory<NoRoutingPersistence>.Create() => new();
    }

    sealed class NoRoutingSaga : Saga<NoRoutingSaga.State>, IAmStartedByMessages<Start>
    {
        public Task Handle(Start message, IMessageHandlerContext context) => Task.CompletedTask;

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<State> mapper) => mapper.MapSaga(s => s.Key).ToMessage<Start>(m => m.Key);

        public sealed class State : ContainSagaData
        {
            public string Key { get; set; } = "";
        }
    }

    public sealed class Start : IMessage
    {
        public string Key { get; set; } = "";
    }
}
