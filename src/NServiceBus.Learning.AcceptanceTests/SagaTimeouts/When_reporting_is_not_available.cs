namespace NServiceBus.AcceptanceTests.SagaTimeouts;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Support;
using AcceptanceTesting.Customization;
using EndpointTemplates;
using Microsoft.Extensions.DependencyInjection;
using NServiceBus.Configuration.AdvancedExtensibility;
using NServiceBus.Features;
using NServiceBus.Pipeline;
using NServiceBus.Routing;
using NServiceBus.Transport;
using NUnit.Framework;

public class When_reporting_is_not_available : NServiceBusAcceptanceTest
{
    [Test]
    public async Task Should_not_report_when_the_connection_details_have_no_timeout_management_queue()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>()
            .WithEndpoint<FakeTimeoutManagement>()
            .WithEndpoint<NoQueueEndpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid() })))
            .Done(c => c.TimeoutFired)
            .Run();

        Assert.That(context.Received, Is.Empty, "Nothing is reported without a timeout management queue");
    }

    [Test]
    public async Task Should_report_to_the_queue_of_the_connection_details()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>()
            .WithEndpoint<FakeTimeoutManagement>()
            .WithEndpoint<ConnectionDetailsEndpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid() })))
            .Done(c => c.Received.Contains("NServiceBus.SagaTimeouts.TimeoutRequested"))
            .Run();

        Assert.That(context.Received, Does.Contain("NServiceBus.SagaTimeouts.EndpointStarted"));
    }

    [Test]
    public async Task A_control_message_on_the_main_queue_should_be_rejected_even_without_reporting()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>()
            .WithEndpoint<NoQueueEndpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid(), SendControlMessage = true })).DoNotFailOnErrorMessages())
            .Done(c => !c.FailedMessages.IsEmpty)
            .Run();

        var failure = context.FailedMessages.Values.Single().Single();
        Assert.That(failure.Exception.Message, Does.Contain("infrastructure message"));
    }

    public class Context : ScenarioContext
    {
        public ConcurrentQueue<string> ReceivedQueue { get; } = new();
        public string[] Received => [.. ReceivedQueue];
        public bool TimeoutFired { get; set; }
        public IMessageDispatcher Dispatcher { get; set; }
        public string MainQueue { get; set; }
    }

    public class FakeTimeoutManagement : EndpointConfigurationBuilder
    {
        public FakeTimeoutManagement() => EndpointSetup<DefaultServer>((c, r) => c.Pipeline.Register(new Capture((Context)r.ScenarioContext), "Captures platform messages"));

        class Capture(Context testContext) : Behavior<IIncomingPhysicalMessageContext>
        {
            public override Task Invoke(IIncomingPhysicalMessageContext context, Func<Task> next)
            {
                testContext.ReceivedQueue.Enqueue(context.MessageHeaders[Headers.EnclosedMessageTypes]);
                return Task.CompletedTask;
            }
        }
    }

    public class NoQueueEndpoint : EndpointConfigurationBuilder
    {
        public NoQueueEndpoint() => EndpointSetup<DefaultServer>((c, r) =>
        {
            c.ReportSagaTimeoutsToServiceControl();
            Configure(c, r);
        });

        [Saga]
        public class NoQueueSaga(Context testContext) : Saga<NoQueueSaga.NoQueueSagaData>, IAmStartedByMessages<StartSaga>, IHandleTimeouts<Fired>
        {
            public Task Handle(StartSaga message, IMessageHandlerContext context) => SagaLogic.Start(testContext, message, context, (c, d, m) => ScheduleTimeout(c, d, m));

            public Task Timeout(Fired state, IMessageHandlerContext context) => SagaLogic.Fired(testContext);

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<NoQueueSagaData> mapper) =>
                mapper.MapSaga(s => s.CorrelationId).ToMessage<StartSaga>(m => m.CorrelationId);

            public class NoQueueSagaData : ContainSagaData
            {
                public Guid CorrelationId { get; set; }
            }
        }
    }

    public class ConnectionDetailsEndpoint : EndpointConfigurationBuilder
    {
        public ConnectionDetailsEndpoint() => EndpointSetup<DefaultServer>((c, r) =>
        {
            c.ServiceControlConnectionDetails($$"""{ "settings": { "ErrorQueue": "error", "TimeoutManagementQueue": "{{Conventions.EndpointNamingConvention(typeof(FakeTimeoutManagement))}}" }, "errors": [] }""");
            c.ReportSagaTimeoutsToServiceControl();
            Configure(c, r);
        });

        [Saga]
        public class DetailsSaga(Context testContext) : Saga<DetailsSaga.DetailsSagaData>, IAmStartedByMessages<StartSaga>, IHandleTimeouts<Fired>
        {
            public Task Handle(StartSaga message, IMessageHandlerContext context) => SagaLogic.Start(testContext, message, context, (c, d, m) => ScheduleTimeout(c, d, m));

            public Task Timeout(Fired state, IMessageHandlerContext context) => SagaLogic.Fired(testContext);

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<DetailsSagaData> mapper) =>
                mapper.MapSaga(s => s.CorrelationId).ToMessage<StartSaga>(m => m.CorrelationId);

            public class DetailsSagaData : ContainSagaData
            {
                public Guid CorrelationId { get; set; }
            }
        }
    }

    static void Configure(EndpointConfiguration c, RunDescriptor r)
    {
        c.GetSettings().Set("ReportingTestContext", r.ScenarioContext);
        c.EnableFeature<CaptureDispatcher>();
    }

    class CaptureDispatcher : Feature
    {
        protected override void Setup(FeatureConfigurationContext context)
        {
            var testContext = context.Settings.Get<Context>("ReportingTestContext");
            context.RegisterStartupTask(sp => new Capture(testContext, sp.GetRequiredService<IMessageDispatcher>(), sp.GetRequiredService<ReceiveAddresses>().MainReceiveAddress));
        }

        class Capture(Context testContext, IMessageDispatcher dispatcher, string mainQueue) : FeatureStartupTask
        {
            protected override Task OnStart(IMessageSession session, CancellationToken cancellationToken = default)
            {
                testContext.Dispatcher = dispatcher;
                testContext.MainQueue = mainQueue;
                return Task.CompletedTask;
            }

            protected override Task OnStop(IMessageSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;
        }
    }

    static class SagaLogic
    {
        public static async Task Start(Context testContext, StartSaga message, IMessageHandlerContext context, Func<IMessageHandlerContext, TimeSpan, Fired, Task<string>> schedule)
        {
            if (message.SendControlMessage)
            {
                var headers = new Dictionary<string, string>
                {
                    [Headers.EnclosedMessageTypes] = "NServiceBus.SagaTimeouts.CancelTimeout",
                    [Headers.ContentType] = "application/vnd.particular.control+json",
                    ["NServiceBus.SagaTimeouts.Protocol"] = "saga-timeouts/1.0",
                    ["NServiceBus.InfrastructureMessage"] = "true"
                };
                var controlMessage = new OutgoingMessage(Guid.NewGuid().ToString(), headers, Encoding.UTF8.GetBytes("{}"));
                await testContext.Dispatcher.Dispatch(new TransportOperations(new TransportOperation(controlMessage, new UnicastAddressTag(testContext.MainQueue))), new TransportTransaction(), context.CancellationToken);
                return;
            }

            _ = await schedule(context, TimeSpan.FromMilliseconds(200), new Fired());
        }

        public static Task Fired(Context testContext)
        {
            testContext.TimeoutFired = true;
            return Task.CompletedTask;
        }
    }

    public class StartSaga : ICommand
    {
        public Guid CorrelationId { get; set; }
        public bool SendControlMessage { get; set; }
    }

    public class Fired;
}
