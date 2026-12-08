namespace NServiceBus.Core.Tests.Serializers;

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Serialization;

[TestFixture]
public class MessageDeserializerResolverTests
{
    [TestCase(ContentTypes.Xml)]
    [TestCase(ContentTypes.Json)]
    public void RetrievesSerializerByContentType(string contentType)
    {
        var expectedResolver = Deserializer(contentType);
        var resolver = new MessageDeserializerResolver(Deserializer("default"), new MessageDeserializer[]
        {
            Deserializer("some/content/type"),
            expectedResolver,
            Deserializer("another/content/type")
        });

        var headers = new Dictionary<string, string>
        {
            {Headers.ContentType, contentType}
        };
        var serializer = resolver.Resolve(headers);
        Assert.That(serializer, Is.SameAs(expectedResolver));
    }

    [Test]
    public void UnknownContentTypeFallsBackToDefaultSerialization()
    {
        var mainSerializer = Deserializer(ContentTypes.Xml);
        var resolver = new MessageDeserializerResolver(mainSerializer, new MessageDeserializer[]
        {
            Deserializer(ContentTypes.Json)
        });

        var headers = new Dictionary<string, string>
        {
            {Headers.ContentType, "unknown/unsupported"}
        };
        var serializer = resolver.Resolve(headers);

        Assert.That(serializer, Is.SameAs(mainSerializer));
    }

    [Test]
    public void NoContentTypeFallsBackToDefaultSerialization()
    {
        var mainSerializer = Deserializer(ContentTypes.Xml);
        var resolver = new MessageDeserializerResolver(mainSerializer, new MessageDeserializer[]
        {
            Deserializer(ContentTypes.Json)
        });

        var serializer = resolver.Resolve([]);

        Assert.That(serializer, Is.EqualTo(mainSerializer));
    }

    [TestCase(null)]
    [TestCase("")]
    public void EmptyContentTypeFallsBackToDefaultSerialization(string headerValue)
    {
        var mainSerializer = Deserializer(ContentTypes.Xml);
        var resolver = new MessageDeserializerResolver(mainSerializer, new MessageDeserializer[]
        {
            Deserializer(ContentTypes.Json)
        });

        var serializer = resolver.Resolve(new Dictionary<string, string>()
        {
            { Headers.ContentType, headerValue}
        });

        Assert.That(serializer, Is.EqualTo(mainSerializer));
    }

    [Test]
    public void MultipleDeserializersWithSameContentTypeShouldThrowException()
    {
        var deserializer1 = Deserializer("my/content/type");
        var deserializer2 = Deserializer("my/content/type");

        Assert.That(() => new MessageDeserializerResolver(Deserializer("xml"), new MessageDeserializer[]
        {
            deserializer1,
            deserializer2
        }), Throws.Exception.TypeOf<Exception>().And.Message.Contains($"Multiple deserializers are registered for content-type '{deserializer1.Serializer.ContentType}'. Remove ambiguous deserializers."));
    }

    static MessageDeserializer Deserializer(string contentType) => new(new FakeSerializer(contentType), false);

    class FakeSerializer : IMessageSerializer
    {
        public FakeSerializer(string contentType)
        {
            ContentType = contentType;
        }

        public void Serialize(object message, Stream stream)
        {
        }

        public object[] Deserialize(ReadOnlyMemory<byte> body, IList<Type> messageTypes = null)
        {
            throw new NotImplementedException();
        }

        public string ContentType { get; }
    }
}