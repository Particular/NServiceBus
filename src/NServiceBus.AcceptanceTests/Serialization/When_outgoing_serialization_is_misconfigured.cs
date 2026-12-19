namespace NServiceBus.AcceptanceTests.Serialization;

using System;
using AcceptanceTesting;
using EndpointTemplates;
using NUnit.Framework;

public class When_outgoing_serialization_is_misconfigured : NServiceBusAcceptanceTest
{
    [Test]
    public void Should_fail_startup_when_rules_for_unrelated_types_match_one_message_type()
    {
        var exception = Assert.CatchAsync<Exception>(() => Scenario.Define<ScenarioContext>()
            .WithEndpoint<Endpoint>(e => e.CustomConfig(c =>
            {
                // Startup can check only the message types that the endpoint knows.
                c.AddMessageType<AuditedAndBilled>();
                AddUnrelatedRules(c);
            }))
            .Done(c => c.EndpointsStarted)
            .Run());

        AssertNamesBothRules(exception);
    }

    [Test]
    public void Should_fail_the_first_send_when_the_message_type_is_unknown_at_startup()
    {
        var exception = Assert.CatchAsync<Exception>(() => Scenario.Define<ScenarioContext>()
            .WithEndpoint<Endpoint>(e => e
                .CustomConfig(AddUnrelatedRules)
                .When(session => session.SendLocal(new AuditedAndBilled())))
            .Done(c => c.EndpointsStarted)
            .Run());

        AssertNamesBothRules(exception);
    }

    static void AddUnrelatedRules(EndpointConfiguration c)
    {
        c.AddOutgoingSerializer<XmlSerializer>().ForMessageType<IAmAudited>();
        c.OutgoingSerialization().ForMessageType<IAmBilled>(ContentTypes.Json);
    }

    static void AssertNamesBothRules(Exception exception)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception.Message, Does.Contain(typeof(IAmAudited).FullName));
            Assert.That(exception.Message, Does.Contain(typeof(IAmBilled).FullName));
            Assert.That(exception.Message, Does.Contain(typeof(AuditedAndBilled).FullName));
        }
    }

    [Test]
    public void Should_fail_startup_when_a_rule_names_an_unknown_content_type()
    {
        var exception = Assert.CatchAsync<Exception>(() => Scenario.Define<ScenarioContext>()
            .WithEndpoint<Endpoint>(e => e.CustomConfig(c => c.OutgoingSerialization().ForDestination("Billing", ContentTypes.Xml)))
            .Done(c => c.EndpointsStarted)
            .Run());

        Assert.That(exception.Message, Does.Contain("names the content type 'text/xml', which no serializer of this endpoint has"));
    }

    [Test]
    public void Should_fail_startup_when_two_outgoing_serializers_have_the_same_content_type()
    {
        var exception = Assert.CatchAsync<Exception>(() => Scenario.Define<ScenarioContext>()
            .WithEndpoint<Endpoint>(e => e.CustomConfig(c =>
            {
                c.AddOutgoingSerializer<SystemJsonSerializer>().ContentType("application/vnd.a+json");
                c.AddOutgoingSerializer<SystemJsonSerializer>().ContentType("application/vnd.a+json");
            }))
            .Done(c => c.EndpointsStarted)
            .Run());

        Assert.That(exception.Message, Does.Contain("Two outgoing serializers have the content type 'application/vnd.a+json'"));
    }

    [Test]
    public void Should_fail_startup_when_an_outgoing_serializer_has_the_content_type_of_the_main_serializer()
    {
        var exception = Assert.CatchAsync<Exception>(() => Scenario.Define<ScenarioContext>()
            .WithEndpoint<Endpoint>(e => e.CustomConfig(c => c.AddOutgoingSerializer<SystemJsonSerializer>()))
            .Done(c => c.EndpointsStarted)
            .Run());

        Assert.That(exception.Message, Does.Contain("has the content type 'application/json' of the main serializer"));
    }

    [Test]
    public void Should_fail_startup_when_an_outgoing_serializer_has_the_content_type_of_an_additional_deserializer()
    {
        var exception = Assert.CatchAsync<Exception>(() => Scenario.Define<ScenarioContext>()
            .WithEndpoint<Endpoint>(e => e.CustomConfig(c =>
            {
                c.AddDeserializer<XmlSerializer>();
                c.AddOutgoingSerializer<XmlSerializer>();
            }))
            .Done(c => c.EndpointsStarted)
            .Run());

        Assert.That(exception.Message, Does.Contain("has the content type 'text/xml' of an additional deserializer"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Should_fail_the_send_when_an_option_names_an_unknown_content_type(bool withRules)
    {
        var exception = Assert.CatchAsync<Exception>(() => Scenario.Define<ScenarioContext>()
            .WithEndpoint<Endpoint>(e => e
                .CustomConfig(c =>
                {
                    if (withRules)
                    {
                        c.OutgoingSerialization().ForMessageType<AuditedAndBilled>(ContentTypes.Json);
                    }
                })
                .When(session =>
                {
                    var options = new SendOptions();
                    options.RouteToThisEndpoint();
                    options.UseSerializer("application/vnd.unknown");
                    return session.Send(new AuditedAndBilled(), options);
                }))
            .Done(c => c.EndpointsStarted)
            .Run());

        Assert.That(exception.Message, Does.Contain("content type 'application/vnd.unknown', which no serializer of this endpoint has"));
    }

    class Endpoint : EndpointConfigurationBuilder
    {
        public Endpoint() => EndpointSetup<DefaultServer>();
    }

    public interface IAmAudited;

    public interface IAmBilled;

    public class AuditedAndBilled : ICommand, IAmAudited, IAmBilled;
}