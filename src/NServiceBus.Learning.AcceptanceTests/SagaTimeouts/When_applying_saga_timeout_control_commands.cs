namespace NServiceBus.AcceptanceTests.SagaTimeouts;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AcceptanceTesting;
using AcceptanceTesting.Customization;
using NServiceBus.Configuration.AdvancedExtensibility;
using EndpointTemplates;
using NServiceBus.Features;
using Microsoft.Extensions.DependencyInjection;
using NServiceBus.MessageMutator;
using NServiceBus.Pipeline;
using NServiceBus.Routing;
using NServiceBus.Transport;
using NUnit.Framework;

public class When_applying_saga_timeout_control_commands : NServiceBusAcceptanceTest
{
    [Test]
    public async Task A_reschedule_command_should_move_the_timeout_replace_the_payload_and_report_the_operation()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>()
            .WithEndpoint<FakeTimeoutManagement>()
            .WithEndpoint<ControlledEndpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid() })))
            .Done(c => c.FiredName != null && c.Events.Any(e => e.Type.EndsWith("TimeoutTriggered")))
            .Run();

        var requested = context.Events.Single(e => e.Type.EndsWith("TimeoutRequested"));
        var rescheduled = context.Events.Single(e => e.Type.EndsWith("TimeoutRescheduled"));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rescheduled.Body["operationId"]!.GetValue<string>(), Is.EqualTo("op-1"));
            Assert.That(rescheduled.Body["version"]!.GetValue<long>(), Is.EqualTo(2));
            Assert.That(rescheduled.Body["timeoutId"]!.GetValue<string>(), Is.EqualTo(requested.Body["timeoutId"]!.GetValue<string>()));
            Assert.That(context.FiredName, Is.EqualTo("edited"), "The operator's payload is what fires");
            Assert.That(context.LogicalMessageTypes, Does.Contain("RescheduleTimeoutCommandDto"), "A user behavior at the logical stage sees the control command");
            Assert.That(context.MutatorSawBusinessMessage, Is.True, "Mutators run for business messages");
            Assert.That(context.MutatorSawControlMessage, Is.False, "Incoming mutators step aside for control messages");
        }
    }

    [Test]
    public async Task A_command_with_a_stale_version_should_be_rejected()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>(c => c.CommandVersion = 7)
            .WithEndpoint<FakeTimeoutManagement>()
            .WithEndpoint<ControlledEndpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid() })))
            .Done(c => c.Events.Any(e => e.Type.EndsWith("TimeoutChangeRejected")))
            .Run();

        var rejected = context.Events.Single(e => e.Type.EndsWith("TimeoutChangeRejected"));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rejected.Body["reason"]!.GetValue<string>(), Is.EqualTo("versionMismatch"));
            Assert.That(rejected.Body["requestedChange"]!.GetValue<string>(), Is.EqualTo("reschedule"));
            Assert.That(rejected.Body["operationId"]!.GetValue<string>(), Is.EqualTo("op-1"));
            Assert.That(context.Events.Any(e => e.Type.EndsWith("TimeoutRescheduled")), Is.False);
        }
    }

    [Test]
    public async Task A_cancel_command_should_cancel_the_timeout()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>(c => c.Cancel = true)
            .WithEndpoint<FakeTimeoutManagement>()
            .WithEndpoint<ControlledEndpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid() })))
            .Done(c => c.Events.Any(e => e.Type.EndsWith("TimeoutCanceled")))
            .Run();

        Assert.That(context.Events.Single(e => e.Type.EndsWith("TimeoutCanceled")).Body["operationId"]!.GetValue<string>(), Is.EqualTo("op-1"));
    }

    [Test]
    public async Task Control_messages_on_the_main_queue_should_be_rejected_as_unrecoverable()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>(c => c.SendControlToMainQueue = true)
            .WithEndpoint<FakeTimeoutManagement>()
            .WithEndpoint<ControlledEndpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid() })).DoNotFailOnErrorMessages())
            .Done(c => !c.FailedMessages.IsEmpty)
            .Run();

        var failure = context.FailedMessages.Values.Single().Single();
        Assert.That(failure.Exception.Message, Does.Contain("infrastructure message"));
        Assert.That(failure.Headers.ContainsKey("NServiceBus.Retries"), Is.False, "No retries for an unrecoverable rejection");
    }

    [Test]
    public async Task A_business_message_on_the_control_queue_should_be_rejected_as_unrecoverable()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>(c => c.SendBusinessMessageToControlQueue = true)
            .WithEndpoint<FakeTimeoutManagement>()
            .WithEndpoint<ControlledEndpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid() })).DoNotFailOnErrorMessages())
            .Done(c => !c.FailedMessages.IsEmpty)
            .Run();

        var failure = context.FailedMessages.Values.Single().Single();
        Assert.That(failure.Exception.Message, Does.Contain("is not an infrastructure message"));
        Assert.That(failure.Headers.ContainsKey("NServiceBus.Retries"), Is.False, "No retries for an unrecoverable rejection");
    }

    [Test]
    public async Task A_business_message_with_the_infrastructure_header_on_the_main_queue_should_be_rejected_before_any_mutator_runs()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>(c => c.SendMarkedBusinessMessageToMainQueue = true)
            .WithEndpoint<FakeTimeoutManagement>()
            .WithEndpoint<ControlledEndpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid() })).DoNotFailOnErrorMessages())
            .Done(c => !c.FailedMessages.IsEmpty)
            .Run();

        var failure = context.FailedMessages.Values.Single().Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure.Exception.Message, Does.Contain("infrastructure message"));
            Assert.That(failure.Headers.ContainsKey("NServiceBus.Retries"), Is.False);
            Assert.That(context.MutatorSawControlMessage, Is.False, "The guard rejects the message before incoming mutators run");
        }
    }

    [TestCase(InvalidCommand.TruncatedBody)]
    [TestCase(InvalidCommand.EmptyBody)]
    [TestCase(InvalidCommand.EmptyBodyWithJsonContentType)]
    [TestCase(InvalidCommand.ControlMessageHeader)]
    public async Task A_control_command_with_an_invalid_body_should_go_to_the_error_queue_without_retries(InvalidCommand invalidCommand)
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>(c => c.InvalidCommand = invalidCommand)
            .WithEndpoint<FakeTimeoutManagement>()
            .WithEndpoint<ControlledEndpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid() })).DoNotFailOnErrorMessages())
            .Done(c => !c.FailedMessages.IsEmpty)
            .Run();

        var failure = context.FailedMessages.Values.Single().Single();
        Assert.That(failure.Exception, Is.InstanceOf<MessageDeserializationException>());
        Assert.That(failure.Headers.ContainsKey("NServiceBus.Retries"), Is.False);
    }

    public enum InvalidCommand
    {
        None,
        TruncatedBody,
        EmptyBody,
        EmptyBodyWithJsonContentType,
        ControlMessageHeader
    }

    public record ReceivedEvent(string Type, JsonNode Body);

    public class Context : ScenarioContext
    {
        public ConcurrentQueue<ReceivedEvent> EventQueue { get; } = new();
        public ReceivedEvent[] Events => [.. EventQueue];
        public string FiredName { get; set; }
        public int CommandVersion { get; set; } = 1;
        public bool Cancel { get; set; }
        public bool SendControlToMainQueue { get; set; }
        public bool SendBusinessMessageToControlQueue { get; set; }
        public bool SendMarkedBusinessMessageToMainQueue { get; set; }
        public InvalidCommand InvalidCommand { get; set; }
        public ConcurrentQueue<string> LogicalMessageTypes { get; } = new();
        public bool MutatorSawControlMessage { get; set; }
        public bool MutatorSawBusinessMessage { get; set; }
        public IMessageDispatcher Dispatcher { get; set; }
        public string MainQueue { get; set; }
        public int Sent;
    }

    public class FakeTimeoutManagement : EndpointConfigurationBuilder
    {
        public FakeTimeoutManagement() => EndpointSetup<DefaultServer>((c, r) => c.Pipeline.Register(new Capture((Context)r.ScenarioContext), "Captures platform messages"));

        class Capture(Context testContext) : Behavior<IIncomingPhysicalMessageContext>
        {
            public override async Task Invoke(IIncomingPhysicalMessageContext context, Func<Task> next)
            {
                var type = context.MessageHeaders[Headers.EnclosedMessageTypes];
                var body = JsonNode.Parse(context.Message.Body.Span)!;
                testContext.EventQueue.Enqueue(new ReceivedEvent(type, body));
                testContext.AddTrace($"event {type}: {body.ToJsonString()}");

                // The first requested event tells the test the control queue and version, so it acts as the operator.
                if (type.EndsWith("TimeoutRequested") && Interlocked.Exchange(ref testContext.Sent, 1) == 0)
                {
                    await SendCommand(testContext, body);
                }
            }

            static async Task SendCommand(Context testContext, JsonNode requested)
            {
                var payload = Convert.FromBase64String(requested["payload"]!["bytes"]!.GetValue<string>());
                var edited = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(payload).Replace("reported", "edited"));
                var common = new JsonObject
                {
                    ["operationId"] = "op-1",
                    ["sagaType"] = requested["sagaType"]!.GetValue<string>(),
                    ["sagaId"] = requested["sagaId"]!.GetValue<string>(),
                    ["timeoutId"] = requested["timeoutId"]!.GetValue<string>(),
                    ["expectedVersion"] = testContext.CommandVersion
                };
                string wireName;
                if (testContext.Cancel)
                {
                    wireName = "NServiceBus.SagaTimeouts.CancelTimeout";
                }
                else
                {
                    wireName = "NServiceBus.SagaTimeouts.RescheduleTimeout";
                    common["dueUtc"] = DateTimeOffset.UtcNow.AddSeconds(1);
                    common["payload"] = new JsonObject
                    {
                        ["contentType"] = requested["payload"]!["contentType"]!.GetValue<string>(),
                        ["bytes"] = Convert.ToBase64String(edited)
                    };
                }

                var headers = new Dictionary<string, string>
                {
                    [Headers.EnclosedMessageTypes] = wireName,
                    [Headers.ContentType] = "application/vnd.particular.control+json",
                    ["NServiceBus.SagaTimeouts.Protocol"] = "saga-timeouts/1.0",
                    ["NServiceBus.InfrastructureMessage"] = "true"
                };
                var destination = testContext.SendControlToMainQueue || testContext.SendMarkedBusinessMessageToMainQueue ? testContext.MainQueue : requested["controlQueue"]!.GetValue<string>();
                var body = testContext.InvalidCommand switch
                {
                    InvalidCommand.TruncatedBody => "{ \"operationId\": ",
                    InvalidCommand.EmptyBody or InvalidCommand.EmptyBodyWithJsonContentType => "",
                    InvalidCommand.None or InvalidCommand.ControlMessageHeader or _ => common.ToJsonString()
                };
                if (testContext.InvalidCommand == InvalidCommand.EmptyBodyWithJsonContentType)
                {
                    headers[Headers.ContentType] = "application/json";
                }

                if (testContext.InvalidCommand == InvalidCommand.ControlMessageHeader)
                {
                    headers[Headers.ControlMessageHeader] = bool.TrueString;
                }

                if (testContext.SendMarkedBusinessMessageToMainQueue)
                {
                    // a business message that claims to be an infrastructure message, on the main queue
                    headers[Headers.ContentType] = "application/json";
                    headers[Headers.EnclosedMessageTypes] = typeof(StartSaga).FullName;
                    body = "{}";
                }

                if (testContext.SendBusinessMessageToControlQueue)
                {
                    // a business message, without the control marker, on the control queue
                    headers.Remove("NServiceBus.InfrastructureMessage");
                    headers[Headers.ContentType] = "application/json";
                    headers[Headers.EnclosedMessageTypes] = typeof(StartSaga).FullName;
                    body = "{}";
                }

                var message = new OutgoingMessage(Guid.NewGuid().ToString(), headers, Encoding.UTF8.GetBytes(body));
                await testContext.Dispatcher.Dispatch(new TransportOperations(new TransportOperation(message, new UnicastAddressTag(destination))), new TransportTransaction());
            }
        }
    }

    public class ControlledEndpoint : EndpointConfigurationBuilder
    {
        public ControlledEndpoint() => EndpointSetup<DefaultServer>((c, r) =>
        {
            c.ReportSagaTimeoutsToServiceControl(Conventions.EndpointNamingConvention(typeof(FakeTimeoutManagement)));
            c.GetSettings().Set("ControlTestContext", r.ScenarioContext);
            c.EnableFeature<CaptureDispatcher>();
            var testContext = (Context)r.ScenarioContext;
            c.Pipeline.Register(new RecordLogicalStage(testContext), "Records the messages that reach the logical stage");
            c.RegisterMessageMutator(new RecordingMutator(testContext));
        });

        class RecordLogicalStage(Context testContext) : Behavior<IIncomingLogicalMessageContext>
        {
            public override Task Invoke(IIncomingLogicalMessageContext context, Func<Task> next)
            {
                testContext.LogicalMessageTypes.Enqueue(context.Message.MessageType.Name);
                return next();
            }
        }

        class RecordingMutator(Context testContext) : NServiceBus.MessageMutator.IMutateIncomingTransportMessages, NServiceBus.MessageMutator.IMutateIncomingMessages
        {
            public Task MutateIncoming(NServiceBus.MessageMutator.MutateIncomingTransportMessageContext context)
            {
                Record(context.Headers);
                return Task.CompletedTask;
            }

            public Task MutateIncoming(NServiceBus.MessageMutator.MutateIncomingMessageContext context)
            {
                Record(context.Headers);
                return Task.CompletedTask;
            }

            void Record(Dictionary<string, string> headers)
            {
                if (headers.ContainsKey("NServiceBus.InfrastructureMessage"))
                {
                    testContext.MutatorSawControlMessage = true;
                }
                else
                {
                    testContext.MutatorSawBusinessMessage = true;
                }
            }
        }

        class CaptureDispatcher : Feature
        {
            protected override void Setup(FeatureConfigurationContext context)
            {
                var testContext = context.Settings.Get<Context>("ControlTestContext");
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

        [Saga]
        public class ControlledSaga(Context testContext) : Saga<ControlledSaga.ControlledSagaData>, IAmStartedByMessages<StartSaga>, IHandleTimeouts<ControlledTimeout>
        {
            public async Task Handle(StartSaga message, IMessageHandlerContext context) =>
                _ = await ScheduleTimeout(context, TimeSpan.FromHours(1), new ControlledTimeout { Name = "reported" });

            public Task Timeout(ControlledTimeout state, IMessageHandlerContext context)
            {
                testContext.FiredName = state.Name;
                return Task.CompletedTask;
            }

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<ControlledSagaData> mapper) =>
                mapper.MapSaga(s => s.CorrelationId).ToMessage<StartSaga>(m => m.CorrelationId);

            public class ControlledSagaData : ContainSagaData
            {
                public Guid CorrelationId { get; set; }
            }
        }
    }

    public class StartSaga : ICommand
    {
        public Guid CorrelationId { get; set; }
    }

    public class ControlledTimeout
    {
        public string Name { get; set; }
    }
}
