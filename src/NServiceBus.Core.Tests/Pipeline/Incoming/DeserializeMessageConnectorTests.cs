namespace NServiceBus.Core.Tests.Pipeline.Incoming;

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using MessageInterfaces.MessageMapper.Reflection;
using NServiceBus.Core.Tests.OpenTelemetry;
using NServiceBus.Pipeline;
using NUnit.Framework;
using Serialization;
using Testing;
using Transport;
using Unicast.Messages;

[TestFixture]
public class DeserializeMessageConnectorTests
{
    [TestCase("{0};{1};")]
    [TestCase(";{0};{1}")]
    [TestCase("{0};;{1}")]
    [TestCase(" ; {0} ; ; {1} ; ")]
    public async Task Should_skip_empty_enclosed_message_type_entries(string headerFormat)
    {
        var header = string.Format(headerFormat, typeof(MyMessage).AssemblyQualifiedName, typeof(IMyEvent).AssemblyQualifiedName);

        var serializer = new CapturingSerializer();
        var connector = CreateConnector(serializer, allowContentTypeInference: false);

        await connector.Invoke(CreateContext(header), _ => Task.CompletedTask);

        Assert.That(serializer.MessageTypes, Is.EqualTo(new[] { typeof(MyMessage), typeof(IMyEvent) }));
    }

    [TestCase("   ")]
    [TestCase(";")]
    [TestCase(" ; ;")]
    public async Task Should_pass_no_types_when_all_entries_are_empty(string header)
    {
        var serializer = new CapturingSerializer();
        var connector = CreateConnector(serializer, allowContentTypeInference: true);

        await connector.Invoke(CreateContext(header), _ => Task.CompletedTask);

        Assert.That(serializer.MessageTypes, Is.Empty);
    }

    [TestCase("   ")]
    [TestCase(";")]
    public void Should_fail_when_all_entries_are_empty_and_inference_is_disabled(string header)
    {
        var connector = CreateConnector(new CapturingSerializer(), allowContentTypeInference: false);

        Assert.ThrowsAsync<MessageDeserializationException>(async () => await connector.Invoke(CreateContext(header), _ => Task.CompletedTask));
    }

    static DeserializeMessageConnector CreateConnector(IMessageSerializer serializer, bool allowContentTypeInference)
    {
        var registry = new MessageMetadataRegistry();
        registry.Initialize(new Conventions().IsMessageType, true);
        registry.RegisterMessageTypes([typeof(MyMessage), typeof(IMyEvent)]);

        var messageMapper = new MessageMapper();
        return new DeserializeMessageConnector(new MessageDeserializerResolver(serializer, []), new LogicalMessageFactory(registry, messageMapper), registry, messageMapper, allowContentTypeInference, new PipelineMetrics(new TestMeterFactory(), "queue", "disc"));
    }

    static TestableIncomingPhysicalMessageContext CreateContext(string enclosedMessageTypes) =>
        new()
        {
            Message = new IncomingMessage("messageId", new Dictionary<string, string>
            {
                { Headers.EnclosedMessageTypes, enclosedMessageTypes }
            }, new ReadOnlyMemory<byte>([1]))
        };

    public interface IMyEvent : IMessage;

    public class MyMessage : IMyEvent;

    class CapturingSerializer : IMessageSerializer
    {
        public IList<Type> MessageTypes { get; private set; }

        public string ContentType => "test";

        public void Serialize(object message, Stream stream) => throw new NotImplementedException();

        public object[] Deserialize(ReadOnlyMemory<byte> body, IList<Type> messageTypes = null)
        {
            MessageTypes = messageTypes;
            return [new MyMessage()];
        }
    }
}