namespace NServiceBus.AcceptanceTests.SagaTimeouts;

using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;
using AcceptanceTesting;
using EndpointTemplates;
using NUnit.Framework;

public class When_managing_saga_timeouts : NServiceBusAcceptanceTest
{
    [Test]
    public async Task A_scheduled_timeout_should_fire_once_with_its_payload()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>()
            .WithEndpoint<Endpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid(), Delay = TimeSpan.FromSeconds(1), Name = "first" })))
            .Done(c => c.FiredNames.Length >= 1)
            .Run();

        Assert.That(context.FiredNames.Single(), Is.EqualTo("first"));
        Assert.That(context.ScheduledTimeoutId, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public async Task A_rescheduled_timeout_should_only_fire_for_the_latest_version()
    {
        Requires.DelayedDelivery();

        var correlationId = Guid.NewGuid();
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Endpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = correlationId, Delay = TimeSpan.FromSeconds(2), Name = "rescheduled", MarkerDelay = TimeSpan.FromSeconds(7), FollowUp = "reschedule", FollowUpDelay = TimeSpan.FromSeconds(4) })))
            .Done(c => c.MarkerFired)
            .Run();

        // the message that was sent for the original due time is stale and must be acknowledged without invoking the handler
        Assert.That(context.FiredNames.Single(), Is.EqualTo("rescheduled"));
        Assert.That(context.FiredAt[0] - context.StartedAt, Is.GreaterThanOrEqualTo(TimeSpan.FromSeconds(3.5)));
    }

    [Test]
    public async Task A_canceled_timeout_should_not_fire()
    {
        Requires.DelayedDelivery();

        var correlationId = Guid.NewGuid();
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Endpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = correlationId, Delay = TimeSpan.FromSeconds(2), Name = "canceled", MarkerDelay = TimeSpan.FromSeconds(5), FollowUp = "cancel" })))
            .Done(c => c.MarkerFired)
            .Run();

        Assert.That(context.FiredNames, Is.Empty);
        Assert.That(context.CancelWasApplied, Is.True);
    }

    [Test]
    public async Task Find_should_stream_matches_only_and_detect_payload_edits()
    {
        Requires.DelayedDelivery();

        var correlationId = Guid.NewGuid();
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Endpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = correlationId, Delay = TimeSpan.FromSeconds(3), Name = "keep", ExtraNames = ExtraNames, MarkerDelay = TimeSpan.FromSeconds(8), FollowUp = "edit" })))
            .Done(c => c.MarkerFired)
            .Run();

        Assert.That(context.FoundCount, Is.EqualTo(1), "Only matching timeouts are returned");
        Assert.That(context.FiredNames, Is.EquivalentTo(ExpectedFiredNames), "The edited payload is delivered, the original message is stale");
    }

    [Test]
    public async Task Completing_the_saga_should_discard_its_timeouts()
    {
        Requires.DelayedDelivery();

        var correlationId = Guid.NewGuid();
        var context = await Scenario.Define<Context>()
            .WithEndpoint<Endpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = correlationId, Delay = TimeSpan.FromSeconds(1), Name = "discarded", MarkerDelay = TimeSpan.FromSeconds(4), FollowUp = "complete" })))
            .Done(c => c.SagaCompleted)
            .Run();

        Assert.That(context.FiredNames, Is.Empty);
    }

    static readonly string[] ExtraNames = ["edit-me", "other"];
    static readonly string[] ExpectedFiredNames = ["keep", "edited", "other"];

    public class Context : ScenarioContext
    {
        public ConcurrentQueue<string> FiredNamesQueue { get; } = new();
        public string[] FiredNames => [.. FiredNamesQueue];
        public ConcurrentQueue<DateTimeOffset> FiredAtQueue { get; } = new();
        public DateTimeOffset[] FiredAt => [.. FiredAtQueue];
        public DateTimeOffset StartedAt { get; set; }
        public string ScheduledTimeoutId { get; set; }
        public bool MarkerFired { get; set; }
        public bool CancelWasApplied { get; set; }
        public int FoundCount { get; set; }
        public bool SagaCompleted { get; set; }
    }

    public class Endpoint : EndpointConfigurationBuilder
    {
        public Endpoint() => EndpointSetup<DefaultServer>();

        [Saga]
        public class TimeoutSaga(Context testContext) : Saga<TimeoutSaga.TimeoutSagaData>,
            IAmStartedByMessages<StartSaga>,
            IHandleMessages<RescheduleAll>,
            IHandleMessages<CancelAll>,
            IHandleMessages<EditPayload>,
            IHandleMessages<CompleteSaga>,
            IHandleTimeouts<NamedTimeout>,
            IHandleTimeouts<Marker>
        {
            public async Task Handle(StartSaga message, IMessageHandlerContext context)
            {
                testContext.StartedAt = DateTimeOffset.UtcNow;
                testContext.ScheduledTimeoutId = await ScheduleTimeout(context, message.Delay, new NamedTimeout { Name = message.Name });
                foreach (var extra in message.ExtraNames ?? [])
                {
                    _ = await ScheduleTimeout(context, message.Delay, new NamedTimeout { Name = extra });
                }

                if (message.MarkerDelay is { } markerDelay)
                {
                    await RequestTimeout(context, markerDelay, new Marker());
                }

                // sent after this message commits, so the saga exists when the follow-up is handled
                switch (message.FollowUp)
                {
                    case "reschedule":
                        await context.SendLocal(new RescheduleAll { CorrelationId = message.CorrelationId, Delay = message.FollowUpDelay });
                        break;
                    case "cancel":
                        await context.SendLocal(new CancelAll { CorrelationId = message.CorrelationId });
                        break;
                    case "edit":
                        await context.SendLocal(new EditPayload { CorrelationId = message.CorrelationId, Match = "edit-me", NewName = "edited" });
                        break;
                    case "complete":
                        await context.SendLocal(new CompleteSaga { CorrelationId = message.CorrelationId });
                        break;
                    default:
                        break;
                }
            }

            public async Task Handle(RescheduleAll message, IMessageHandlerContext context)
            {
                var all = await FindTimeouts<NamedTimeout>(_ => true);
                foreach (var timeout in all)
                {
                    await RescheduleTimeout(timeout.Id, DateTimeOffset.UtcNow + message.Delay);
                }
            }

            public async Task Handle(CancelAll message, IMessageHandlerContext context)
            {
                var all = await FindTimeouts<NamedTimeout>(_ => true);
                foreach (var timeout in all)
                {
                    await CancelTimeout(timeout.Id);
                }

                testContext.CancelWasApplied = all.Count > 0 && await GetTimeout<NamedTimeout>(all[0].Id) is null;
            }

            public async Task Handle(EditPayload message, IMessageHandlerContext context)
            {
                var matches = await FindTimeouts<NamedTimeout>(t => t.Payload.Name == message.Match);
                testContext.FoundCount = matches.Count;
                foreach (var match in matches)
                {
                    match.Payload.Name = message.NewName;
                }
            }

            public async Task Handle(CompleteSaga message, IMessageHandlerContext context)
            {
                MarkAsComplete();
                testContext.SagaCompleted = true;
                await Task.CompletedTask;
            }

            public Task Timeout(NamedTimeout state, IMessageHandlerContext context)
            {
                testContext.FiredNamesQueue.Enqueue(state.Name);
                testContext.FiredAtQueue.Enqueue(DateTimeOffset.UtcNow);
                return Task.CompletedTask;
            }

            public Task Timeout(Marker state, IMessageHandlerContext context)
            {
                testContext.MarkerFired = true;
                return Task.CompletedTask;
            }

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<TimeoutSagaData> mapper) =>
                mapper.MapSaga(s => s.CorrelationId)
                    .ToMessage<StartSaga>(m => m.CorrelationId)
                    .ToMessage<RescheduleAll>(m => m.CorrelationId)
                    .ToMessage<CancelAll>(m => m.CorrelationId)
                    .ToMessage<EditPayload>(m => m.CorrelationId)
                    .ToMessage<CompleteSaga>(m => m.CorrelationId);

            public class TimeoutSagaData : ContainSagaData
            {
                public Guid CorrelationId { get; set; }
            }
        }
    }

    public class StartSaga : ICommand
    {
        public Guid CorrelationId { get; set; }
        public TimeSpan Delay { get; set; }
        public string Name { get; set; }
        public string[] ExtraNames { get; set; }
        public TimeSpan? MarkerDelay { get; set; }
        public string FollowUp { get; set; }
        public TimeSpan FollowUpDelay { get; set; }
    }

    public class RescheduleAll : ICommand
    {
        public Guid CorrelationId { get; set; }
        public TimeSpan Delay { get; set; }
    }

    public class CancelAll : ICommand
    {
        public Guid CorrelationId { get; set; }
    }

    public class EditPayload : ICommand
    {
        public Guid CorrelationId { get; set; }
        public string Match { get; set; }
        public string NewName { get; set; }
    }

    public class CompleteSaga : ICommand
    {
        public Guid CorrelationId { get; set; }
    }

    public class NamedTimeout
    {
        public string Name { get; set; }
    }

    public class Marker;
}
