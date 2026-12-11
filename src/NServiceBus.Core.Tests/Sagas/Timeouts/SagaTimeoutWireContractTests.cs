#nullable enable

namespace NServiceBus.Core.Tests.Sagas.Timeouts;

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using NServiceBus.Routing;
using NServiceBus.ServicePlatform;
using NServiceBus.Transport;
using NUnit.Framework;

/// <summary>
/// The sample bodies are copies of the approved wire samples of the ServiceControl timeout component. A body must survive a read and write
/// through Core's types unchanged, which proves Core reads and produces the shape ServiceControl approves.
/// </summary>
[TestFixture]
public class SagaTimeoutWireContractTests
{
    const string Ids = """
        "timeoutId": "0a1b2c3d4e5f60718293a4b5c6d7e8f9", "version": 2, "endpointName": "Sales", "hostId": "6f1d3f0e-2c5b-4f55-9d41-0b7d0f7a9e11",
        "sagaType": "Sales.OrderSaga", "sagaId": "2f9c1a52-5d38-4a5b-8d0e-3b6d5a1c7e90", "sentUtc": "2026-12-01T12:10:00+00:00", "controlQueue": "Sales.control"
        """;

    static IEnumerable<TestCaseData> Samples()
    {
        yield return Case("TimeoutRequested", SagaTimeoutsJsonContext.Default.TimeoutRequestedDto, """
            { "timeoutType": "Sales.OrderTimedOut", "dueUtc": "2026-12-01T13:00:00+00:00", "timeoutMessageId": "0a1b2c3d4e5f60718293a4b5c6d7e8fa", "correlationValue": "order-1",
              "payload": { "contentType": "application/json", "bytes": "eyJvcmRlcklkIjoib3JkZXItMSJ9" },
              "timeoutId": "0a1b2c3d4e5f60718293a4b5c6d7e8f9", "version": 1, "endpointName": "Sales", "hostId": "6f1d3f0e-2c5b-4f55-9d41-0b7d0f7a9e11",
              "sagaType": "Sales.OrderSaga", "sagaId": "2f9c1a52-5d38-4a5b-8d0e-3b6d5a1c7e90", "sentUtc": "2026-12-01T12:00:00+00:00", "controlQueue": "Sales.control", "routing": "tenant-a" }
            """);
        yield return Case("TimeoutRescheduled", SagaTimeoutsJsonContext.Default.TimeoutRescheduledDto, """
            { "timeoutType": "Sales.OrderTimedOut", "dueUtc": "2026-12-02T12:00:00+00:00", "timeoutMessageId": "0a1b2c3d4e5f60718293a4b5c6d7e8fb",
              "payload": { "contentType": "application/json", "bytes": "eyJvcmRlcklkIjoib3JkZXItMSJ9" },
              "timeoutId": "0a1b2c3d4e5f60718293a4b5c6d7e8f9", "version": 2, "endpointName": "Sales", "hostId": "6f1d3f0e-2c5b-4f55-9d41-0b7d0f7a9e11",
              "sagaType": "Sales.OrderSaga", "sagaId": "2f9c1a52-5d38-4a5b-8d0e-3b6d5a1c7e90", "sentUtc": "2026-12-01T12:05:00+00:00", "controlQueue": "Sales.control", "operationId": "op-1" }
            """);
        yield return Case("TimeoutCanceled", SagaTimeoutsJsonContext.Default.TimeoutCanceledDto, "{" + Ids + ", \"operationId\": \"op-2\" }");
        yield return Case("TimeoutTriggered", SagaTimeoutsJsonContext.Default.TimeoutTriggeredDto, "{" + Ids + "}");
        yield return Case("TimeoutChangeRejected", SagaTimeoutsJsonContext.Default.TimeoutChangeRejectedDto, "{ \"reason\": \"versionMismatch\", \"requestedChange\": \"cancel\"," + Ids + ", \"operationId\": \"op-3\" }");
        yield return Case("TimeoutCanceled.noControlCommands", SagaTimeoutsJsonContext.Default.TimeoutCanceledDto, "{" + Ids.Replace("\"controlQueue\": \"Sales.control\"", "\"controlQueue\": \"\"") + ", \"controlCommands\": false }");
        yield return Case("EndpointStarted.noControlCommands", SagaTimeoutsJsonContext.Default.EndpointStartedDto, """
            { "endpointName": "Sales", "hostId": "6f1d3f0e-2c5b-4f55-9d41-0b7d0f7a9e11", "sentUtc": "2026-12-01T12:00:00+00:00", "protocol": "saga-timeouts/1.0", "controlCommands": false }
            """);
        yield return Case("SagaCompleted", SagaTimeoutsJsonContext.Default.SagaCompletedDto, """
            { "endpointName": "Sales", "hostId": "6f1d3f0e-2c5b-4f55-9d41-0b7d0f7a9e11", "sagaType": "Sales.OrderSaga", "sagaId": "2f9c1a52-5d38-4a5b-8d0e-3b6d5a1c7e90", "sentUtc": "2026-12-01T14:00:00+00:00" }
            """);
        yield return Case("EndpointStarted", SagaTimeoutsJsonContext.Default.EndpointStartedDto, """
            { "endpointName": "Sales", "hostId": "6f1d3f0e-2c5b-4f55-9d41-0b7d0f7a9e11", "sentUtc": "2026-12-01T12:00:00+00:00", "protocol": "saga-timeouts/1.0" }
            """);
        yield return Case("RescheduleTimeout", SagaTimeoutsJsonContext.Default.RescheduleTimeoutCommandDto, """
            { "operationId": "op-42", "sagaType": "Sales.OrderSaga", "sagaId": "2f9c1a52-5d38-4a5b-8d0e-3b6d5a1c7e90", "timeoutId": "0a1b2c3d4e5f60718293a4b5c6d7e8f9", "expectedVersion": 2,
              "dueUtc": "2026-12-03T12:00:00+00:00", "payload": { "contentType": "application/json", "bytes": "eyJvcmRlcklkIjoib3JkZXItMSIsImVkaXRlZCI6dHJ1ZX0=" } }
            """);
        yield return Case("RescheduleTimeout.minimal", SagaTimeoutsJsonContext.Default.RescheduleTimeoutCommandDto, """
            { "operationId": "op-42", "sagaType": "Sales.OrderSaga", "sagaId": "2f9c1a52-5d38-4a5b-8d0e-3b6d5a1c7e90", "timeoutId": "0a1b2c3d4e5f60718293a4b5c6d7e8f9", "expectedVersion": 2, "dueUtc": "2026-12-01T12:00:00+00:00" }
            """);
        yield return Case("CancelTimeout", SagaTimeoutsJsonContext.Default.CancelTimeoutCommandDto, """
            { "operationId": "op-42", "sagaType": "Sales.OrderSaga", "sagaId": "2f9c1a52-5d38-4a5b-8d0e-3b6d5a1c7e90", "timeoutId": "0a1b2c3d4e5f60718293a4b5c6d7e8f9", "expectedVersion": 2 }
            """);
    }

    static TestCaseData Case<T>(string name, JsonTypeInfo<T> typeInfo, string json) => new TestCaseData(typeInfo, json) { TestName = name };

    [TestCaseSource(nameof(Samples))]
    public void Approved_sample_should_round_trip_through_core_types<T>(JsonTypeInfo<T> typeInfo, string json)
    {
        var value = JsonSerializer.Deserialize(json, typeInfo)!;
        var written = JsonSerializer.Serialize(value, typeInfo);

        Assert.That(JsonNode.DeepEquals(JsonNode.Parse(written), JsonNode.Parse(json)), Is.True, $"Written: {written}");
    }

    [Test]
    public async Task Endpoint_started_should_go_to_the_timeout_queue_with_the_wire_name_and_protocol_header()
    {
        var dispatcher = new CapturingDispatcher();
        var channel = new MessagingBasedServicePlatformChannel(dispatcher, new UnicastAddressTag("Particular.ServiceControl"), "Sales");
        var reporter = new SagaTimeoutReporter(channel.ForQueue("Particular.ServiceControl.timeouts"), "Sales", System.Guid.Parse("6f1d3f0e-2c5b-4f55-9d41-0b7d0f7a9e11"), "Sales.control", "Particular.ServiceControl.timeouts");

        await reporter.ReportEndpointStarted();

        var operation = dispatcher.Operations.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(operation.Destination, Is.EqualTo("Particular.ServiceControl.timeouts"));
            Assert.That(operation.Message.Headers[Headers.EnclosedMessageTypes], Is.EqualTo("NServiceBus.SagaTimeouts.EndpointStarted"));
            Assert.That(operation.Message.Headers["NServiceBus.SagaTimeouts.Protocol"], Is.EqualTo("saga-timeouts/1.0"));
            var body = JsonNode.Parse(operation.Message.Body.Span)!;
            Assert.That(body["hostId"]!.GetValue<string>(), Is.EqualTo("6f1d3f0e-2c5b-4f55-9d41-0b7d0f7a9e11"));
            Assert.That(body["protocol"]!.GetValue<string>(), Is.EqualTo("saga-timeouts/1.0"));
        }
    }

    [Test]
    public async Task Reporter_should_mark_an_endpoint_that_cannot_take_control_commands()
    {
        var dispatcher = new CapturingDispatcher();
        var channel = new MessagingBasedServicePlatformChannel(dispatcher, new UnicastAddressTag("Particular.ServiceControl"), "Sales");
        var reporter = new SagaTimeoutReporter(channel.ForQueue("sc.timeouts"), "Sales", System.Guid.NewGuid(), "Sales.control", "sc.timeouts", controlCommands: false);

        await reporter.ReportEndpointStarted();

        var body = JsonNode.Parse(dispatcher.Operations.Single().Message.Body.Span)!;
        Assert.That(body["controlCommands"]!.GetValue<bool>(), Is.False);
        Assert.That(reporter.ControlQueue, Is.Null);
    }

    [Test]
    public async Task Reporter_should_not_write_control_commands_when_the_endpoint_takes_them()
    {
        var dispatcher = new CapturingDispatcher();
        var channel = new MessagingBasedServicePlatformChannel(dispatcher, new UnicastAddressTag("Particular.ServiceControl"), "Sales");
        var reporter = new SagaTimeoutReporter(channel.ForQueue("sc.timeouts"), "Sales", System.Guid.NewGuid(), "Sales.control", "sc.timeouts");

        await reporter.ReportEndpointStarted();

        Assert.That(JsonNode.Parse(dispatcher.Operations.Single().Message.Body.Span)!.AsObject().ContainsKey("controlCommands"), Is.False);
    }

    sealed class CapturingDispatcher : IMessageDispatcher
    {
        public List<UnicastTransportOperation> Operations { get; } = [];

        public Task Dispatch(TransportOperations outgoingMessages, TransportTransaction transaction, CancellationToken cancellationToken = default)
        {
            Operations.AddRange(outgoingMessages.UnicastTransportOperations);
            return Task.CompletedTask;
        }
    }
}
