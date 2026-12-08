namespace NServiceBus.Core.Tests.Pipeline.Incoming;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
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
public class DeserializeMessageConnectorZeroLengthTests
{
    [Test]
    public async Task Should_deserialize_empty_body_when_serializer_supports_zero_length_messages()
    {
        var serializer = new FakeSerializer("application/x-protobuf", supportsZeroLengthMessages: true);

        var handled = await Receive(serializer, EmptyMessageWithHeaders(typeof(MyMessage).FullName));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(serializer.DeserializeCalls, Is.EqualTo(1));
            Assert.That(handled, Has.Count.EqualTo(1));
            Assert.That(handled[0], Is.InstanceOf<MyMessage>());
        }
    }

    [Test]
    public async Task Should_skip_empty_body_when_serializer_does_not_support_zero_length_messages()
    {
        var serializer = new FakeSerializer("application/json", supportsZeroLengthMessages: false);

        var handled = await Receive(serializer, EmptyMessageWithHeaders(typeof(MyMessage).FullName));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(serializer.DeserializeCalls, Is.Zero);
            Assert.That(handled, Is.Empty);
        }
    }

    [TestCase(null)]
    [TestCase("Some.Unknown.MessageType")]
    public void Should_fail_empty_body_without_known_message_type_when_inference_is_disabled(string enclosedMessageTypes)
    {
        var serializer = new FakeSerializer("application/x-protobuf", supportsZeroLengthMessages: true);

        Assert.ThrowsAsync<MessageDeserializationException>(() => Receive(serializer, EmptyMessageWithHeaders(enclosedMessageTypes), allowMessageTypeInference: false));
        Assert.That(serializer.DeserializeCalls, Is.Zero);
    }

    [TestCase(null)]
    [TestCase("Some.Unknown.MessageType")]
    public async Task Should_pass_empty_body_without_known_message_type_to_serializer_when_inference_is_enabled(string enclosedMessageTypes)
    {
        var serializer = new FakeSerializer("application/x-protobuf", supportsZeroLengthMessages: true);

        await Receive(serializer, EmptyMessageWithHeaders(enclosedMessageTypes), allowMessageTypeInference: true);

        Assert.That(serializer.DeserializeCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task Should_use_zero_length_support_of_the_resolved_additional_deserializer()
    {
        var mainSerializer = new FakeSerializer("application/json", supportsZeroLengthMessages: false);
        var additionalDeserializer = new FakeSerializer("application/x-protobuf", supportsZeroLengthMessages: true);

        var message = EmptyMessageWithHeaders(typeof(MyMessage).FullName);
        message.Headers[Headers.ContentType] = additionalDeserializer.ContentType;

        var handled = await Receive(mainSerializer, message, [additionalDeserializer]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(mainSerializer.DeserializeCalls, Is.Zero);
            Assert.That(additionalDeserializer.DeserializeCalls, Is.EqualTo(1));
            Assert.That(handled, Has.Count.EqualTo(1));
        }
    }

    static IncomingMessage EmptyMessageWithHeaders(string enclosedMessageTypes)
    {
        var headers = new Dictionary<string, string>();
        if (enclosedMessageTypes != null)
        {
            headers[Headers.EnclosedMessageTypes] = enclosedMessageTypes;
        }

        return new IncomingMessage("messageId", headers, ReadOnlyMemory<byte>.Empty);
    }

    static async Task<List<object>> Receive(FakeSerializer mainSerializer, IncomingMessage message, FakeSerializer[] additionalDeserializers = null, bool allowMessageTypeInference = true, CancellationToken cancellationToken = default)
    {
        // The flag comes from the serializer's SerializationDefinition, which these tests don't build.
        static MessageDeserializer ToDeserializer(FakeSerializer serializer) => new(serializer, serializer.SupportsZeroLengthMessages);

        var registry = new MessageMetadataRegistry();
        registry.Initialize(new Conventions().IsMessageType, true);
        registry.RegisterMessageTypes([typeof(MyMessage)]);

        var messageMapper = new MessageMapper();
        var connector = new DeserializeMessageConnector(
            new MessageDeserializerResolver(ToDeserializer(mainSerializer), (additionalDeserializers ?? []).Select(ToDeserializer)),
            new LogicalMessageFactory(registry, messageMapper),
            registry,
            messageMapper,
            allowMessageTypeInference,
            new PipelineMetrics(new TestMeterFactory(), "queue", "discriminator"));

        var context = new TestableIncomingPhysicalMessageContext { Message = message };
        var handled = new List<object>();

        cancellationToken.ThrowIfCancellationRequested();

        await connector.Invoke(context, logicalContext =>
        {
            handled.Add(logicalContext.Message.Instance);
            return Task.CompletedTask;
        });

        return handled;
    }

    class MyMessage : IMessage;

    class FakeSerializer(string contentType, bool supportsZeroLengthMessages) : IMessageSerializer
    {
        public string ContentType { get; } = contentType;

        public bool SupportsZeroLengthMessages { get; } = supportsZeroLengthMessages;

        public int DeserializeCalls { get; private set; }

        public void Serialize(object message, Stream stream) => throw new NotImplementedException();

        public object[] Deserialize(ReadOnlyMemory<byte> body, IList<Type> messageTypes = null)
        {
            DeserializeCalls++;
            return [new MyMessage()];
        }
    }
}