namespace NServiceBus.AcceptanceTests.SagaTimeouts;

using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using NUnit.Framework;
using NServiceBus.Pipeline;

public class When_reporting_saga_timeouts : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_send_wire_events_to_the_timeout_management_queue_and_the_endpoint_started_message()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>()
            .WithEndpoint<FakeTimeoutManagement>()
            .WithEndpoint<ReportingEndpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid() })))
            .Done(c => c.Received.Select(m => m.Type).Contains("NServiceBus.SagaTimeouts.SagaCompleted"))
            .Run();

        var received = context.Received.ToArray();
        var types = received.Select(m => m.Type).ToArray();
        Assert.That(types, Does.Contain("NServiceBus.SagaTimeouts.EndpointStarted"));
        Assert.That(types, Does.Contain("NServiceBus.SagaTimeouts.TimeoutRequested"));
        Assert.That(types, Does.Contain("NServiceBus.SagaTimeouts.TimeoutCanceled"));
        Assert.That(types, Does.Contain("NServiceBus.SagaTimeouts.SagaCompleted"));

        var requested = received.Single(m => m.Type == "NServiceBus.SagaTimeouts.TimeoutRequested");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(requested.Headers["NServiceBus.SagaTimeouts.Protocol"], Is.EqualTo("saga-timeouts/1.0"));
            Assert.That(requested.Body["version"]!.GetValue<long>(), Is.EqualTo(1));
            Assert.That(requested.Body["controlQueue"]!.GetValue<string>(), Does.EndWith(".control"));
            Assert.That(requested.Body["payload"]!["contentType"]!.GetValue<string>(), Is.Not.Empty);
            Assert.That(requested.Body["timeoutType"]!.GetValue<string>(), Does.EndWith(nameof(ReportedTimeout)));
        }

        var canceled = received.Single(m => m.Type == "NServiceBus.SagaTimeouts.TimeoutCanceled");
        Assert.That(canceled.Body["timeoutId"]!.GetValue<string>(), Is.EqualTo(requested.Body["timeoutId"]!.GetValue<string>()));
    }

    public record ReceivedMessage(string Type, System.Collections.Generic.Dictionary<string, string> Headers, JsonNode Body);

    public class Context : ScenarioContext
    {
        public ConcurrentQueue<ReceivedMessage> Received { get; } = new();
    }

    public class FakeTimeoutManagement : EndpointConfigurationBuilder
    {
        public FakeTimeoutManagement() => EndpointSetup<DefaultServer>((c, r) => c.Pipeline.Register(new CaptureBehavior((Context)r.ScenarioContext), "Captures the platform messages"));

        class CaptureBehavior(Context testContext) : Behavior<IIncomingPhysicalMessageContext>
        {
            public override Task Invoke(IIncomingPhysicalMessageContext context, Func<Task> next)
            {
                testContext.Received.Enqueue(new ReceivedMessage(context.MessageHeaders[Headers.EnclosedMessageTypes], new(context.MessageHeaders), JsonNode.Parse(context.Message.Body.Span)));
                return Task.CompletedTask;
            }
        }
    }

    public class ReportingEndpoint : EndpointConfigurationBuilder
    {
        public ReportingEndpoint() => EndpointSetup<DefaultServer>(c => c.ReportSagaTimeoutsToServiceControl(Conventions.EndpointNamingConvention(typeof(FakeTimeoutManagement))));

        [Saga]
        public class ReportingSaga : Saga<ReportingSaga.ReportingSagaData>, IAmStartedByMessages<StartSaga>, IHandleMessages<Cancel>, IHandleTimeouts<ReportedTimeout>
        {
            public async Task Handle(StartSaga message, IMessageHandlerContext context)
            {
                _ = await ScheduleTimeout(context, TimeSpan.FromHours(1), new ReportedTimeout { Name = "reported" });
                await context.SendLocal(new Cancel { CorrelationId = message.CorrelationId });
            }

            public async Task Handle(Cancel message, IMessageHandlerContext context)
            {
                foreach (var timeout in await FindTimeouts<ReportedTimeout>(_ => true))
                {
                    await CancelTimeout(timeout.Id);
                }

                MarkAsComplete();
            }

            public Task Timeout(ReportedTimeout state, IMessageHandlerContext context) => Task.CompletedTask;

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<ReportingSagaData> mapper) =>
                mapper.MapSaga(s => s.CorrelationId).ToMessage<StartSaga>(m => m.CorrelationId).ToMessage<Cancel>(m => m.CorrelationId);

            public class ReportingSagaData : ContainSagaData
            {
                public Guid CorrelationId { get; set; }
            }
        }
    }

    public class StartSaga : ICommand
    {
        public Guid CorrelationId { get; set; }
    }

    public class Cancel : ICommand
    {
        public Guid CorrelationId { get; set; }
    }

    public class ReportedTimeout
    {
        public string Name { get; set; }
    }
}
