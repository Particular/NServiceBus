#if NET11_0_OR_GREATER
namespace NServiceBus.Serializers.XML.Test;

using System.IO;
using System.Text;
using NUnit.Framework;

[TestFixture]
public class UnionAndClosedHierarchyTests
{
    [Test]
    public void Should_round_trip_union_property_with_value_case()
    {
        var result = RoundTrip(new MessageWithUnion { Quantity = 42 });

        Assert.That(result.Quantity.Value, Is.EqualTo(42));
    }

    [Test]
    public void Should_round_trip_union_property_with_reference_case()
    {
        var result = RoundTrip(new MessageWithUnion { Quantity = "forty-two" });

        Assert.That(result.Quantity.Value, Is.EqualTo("forty-two"));
    }

    [Test]
    public void Should_round_trip_union_property_without_case()
    {
        var result = RoundTrip(new MessageWithUnion());

        Assert.That(result.Quantity.Value, Is.Null);
    }

    [Test]
    public void Should_round_trip_union_property_with_object_cases()
    {
        var result = RoundTrip(new MessageWithObjectUnion { Method = new InvoicePayment { Reference = "INV-1" } });

        Assert.That(result.Method.Value, Is.TypeOf<InvoicePayment>().With.Property(nameof(InvoicePayment.Reference)).EqualTo("INV-1"));
    }

    [Test]
    public void Should_round_trip_closed_base_type_property()
    {
        var result = RoundTrip(new MessageWithClosedProperty { Payment = new CardPayment { Number = "4111" } });

        Assert.That(result.Payment, Is.TypeOf<CardPayment>().With.Property(nameof(CardPayment.Number)).EqualTo("4111"));
    }

    [Test]
    public void Should_round_trip_message_type_derived_from_closed_type()
    {
        var result = RoundTrip(new CardPaymentReceived { OrderId = "A-1", Number = "4111" });

        Assert.That(result.OrderId, Is.EqualTo("A-1"));
        Assert.That(result.Number, Is.EqualTo("4111"));
    }

    static T RoundTrip<T>(T message)
    {
        using var stream = new MemoryStream();
        SerializerFactory.Create<T>().Serialize(message, stream);
        var body = stream.ToArray();
        TestContext.Out.WriteLine($"Payload: {Encoding.UTF8.GetString(body)}");

        return (T)SerializerFactory.Create<T>().Deserialize(body, [typeof(T)])[0];
    }

    public class MessageWithUnion : IMessage
    {
        public Quantity Quantity { get; set; }
    }

    public class MessageWithObjectUnion : IMessage
    {
        public PaymentMethod Method { get; set; }
    }

    public class MessageWithClosedProperty : IMessage
    {
        public Payment Payment { get; set; }
    }

    public closed class Payment;

    public class CardPayment : Payment
    {
        public string Number { get; set; }
    }

    public class InvoicePayment : Payment
    {
        public string Reference { get; set; }
    }

    public closed class PaymentEvent : IEvent
    {
        public string OrderId { get; set; }
    }

    public class CardPaymentReceived : PaymentEvent
    {
        public string Number { get; set; }
    }

    public union Quantity(int, string);

    public union PaymentMethod(CardPayment, InvoicePayment);
}
#endif
