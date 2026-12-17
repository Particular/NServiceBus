#nullable enable

namespace NServiceBus.Core.Tests.Pipeline.Incoming;

using NServiceBus.Testing;
using NUnit.Framework;

[TestFixture]
public class InfrastructureMessageExtensionsTests
{
    [TestCase("true", true)]
    [TestCase("True", true)]
    [TestCase("TRUE", true)]
    [TestCase("false", false)]
    [TestCase("False", false)]
    [TestCase("", false)]
    [TestCase("yes", false)]
    public void Should_read_the_infrastructure_header(string value, bool expected)
    {
        var context = new TestableIncomingLogicalMessageContext();
        context.MessageHeaders[Headers.InfrastructureMessage] = value;

        Assert.That(context.IsInfrastructureMessage(), Is.EqualTo(expected));
    }

    [Test]
    public void Should_be_false_without_the_header()
    {
        var context = new TestableIncomingPhysicalMessageContext();

        Assert.That(context.IsInfrastructureMessage(), Is.False);
    }

    [Test]
    public void Should_not_confuse_the_header_only_control_message_marker_with_the_infrastructure_marker()
    {
        var context = new TestableIncomingLogicalMessageContext();
        context.MessageHeaders[Headers.ControlMessageHeader] = bool.TrueString;

        Assert.That(context.IsInfrastructureMessage(), Is.False);
    }
}
