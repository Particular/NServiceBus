namespace NServiceBus.Benchmarks;

using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.IO;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Pipeline;
using Routing;
using Serialization;
using Unicast.Messages;

// Measures one send through SerializeMessageConnector, with a serializer that writes a fixed payload so that only the connector's work differs.
[MemoryDiagnoser]
public class SerializeMessageConnectorBenchmarks
{
    [GlobalSetup]
    public void Setup()
    {
        var registry = new MessageMetadataRegistry();
        registry.Initialize(new Conventions().IsMessageType, true);
        registry.RegisterMessageTypes([typeof(OrderAccepted), typeof(OrderPlaced)]);

        var metrics = new PipelineMetrics(new NoOpMeterFactory(), "Sales", null);
        var mainSerializer = new FakeSerializer("application/json");

#if SPIKE
        // SerializationFeature creates a selector on every endpoint, so that UseSerializer options apply without rules.
        var noRulesSelector = new OutgoingSerializerSelector(mainSerializer, [], new OutgoingSerializationConfiguration(), []);
        noRules = new SerializeMessageConnector(mainSerializer, registry, metrics, noRulesSelector, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
#else
        noRules = new SerializeMessageConnector(mainSerializer, registry, metrics);
#endif
#if SPIKE
        var configuration = new OutgoingSerializationConfiguration();
        var registration = new OutgoingSerializerRegistration(Tuple.Create<SerializationDefinition, Settings.SettingsHolder>(new SystemJsonSerializer(), new Settings.SettingsHolder()))
        {
            Serializer = new FakeSerializer("application/vnd.second+json")
        };
        configuration.Registrations.Add(registration);
        configuration.DestinationRules.Add(new DestinationRule("Billing", new SerializerReference(null, registration)));
        configuration.MessageTypeRules.Add(new MessageTypeRule(typeof(IEvent), new SerializerReference(null, registration)));
        configuration.MessageTypeRules.Add(new MessageTypeRule(typeof(OrderPlaced), new SerializerReference("application/json", null)));

        var selector = new OutgoingSerializerSelector(mainSerializer, [registration.Serializer], configuration, [typeof(OrderAccepted), typeof(OrderPlaced)]);
        threeRules = new SerializeMessageConnector(mainSerializer, registry, metrics, selector, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
#endif
    }

    [Benchmark(Baseline = true)]
    public Task NoOutgoingSerializers() => noRules.Invoke(CreateContext("Billing"), Next);

#if SPIKE
    [Benchmark]
    public Task ThreeRules_DestinationMatches() => threeRules.Invoke(CreateContext("Billing"), Next);

    [Benchmark]
    public Task ThreeRules_NoRuleMatches() => threeRules.Invoke(CreateContext("Shipping"), Next);
#endif

    // The internal context, without a parent; the Testable fakes allocate a service collection per context, which dominates the measurement.
    static OutgoingLogicalMessageContext CreateContext(string destination)
    {
#if SPIKE
        RoutingStrategy[] strategies = [new UnicastRoutingStrategy(destination) { Endpoint = destination }];
#else
        RoutingStrategy[] strategies = [new UnicastRoutingStrategy(destination)];
#endif
        var headers = new Dictionary<string, string> { [Headers.MessageIntent] = nameof(MessageIntent.Send) };
        return new OutgoingLogicalMessageContext("6f1c", headers, new OutgoingLogicalMessage(typeof(OrderAccepted), Message), strategies, null!);
    }

    static readonly Func<IOutgoingPhysicalMessageContext, Task> Next = _ => Task.CompletedTask;
    static readonly OrderAccepted Message = new();

    SerializeMessageConnector noRules;
#if SPIKE
    SerializeMessageConnector threeRules;
#endif

    sealed class FakeSerializer(string contentType) : IMessageSerializer
    {
        public void Serialize(object message, Stream stream) => stream.Write(Payload);

        public object[] Deserialize(ReadOnlyMemory<byte> body, IList<Type> messageTypes = null) => throw new NotSupportedException();

        public string ContentType { get; } = contentType;

        static readonly byte[] Payload = "{\"OrderId\":\"6f1c\"}"u8.ToArray();
    }

    sealed class NoOpMeterFactory : IMeterFactory
    {
        public Meter Create(MeterOptions options) => new(options);

        public void Dispose()
        {
        }
    }

    public class OrderAccepted : ICommand;

    public class OrderPlaced : IEvent;
}