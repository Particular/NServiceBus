namespace NServiceBus.AcceptanceTests.SagaTimeouts;

using System;
using System.Threading.Tasks;
using AcceptanceTesting;
using EndpointTemplates;
using NUnit.Framework;

public class When_timeout_management_is_disabled : NServiceBusAcceptanceTest
{
    [Test]
    public async Task An_opted_out_saga_should_keep_fire_and_forget_timeouts_and_throw_from_the_management_APIs()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>()
            .WithEndpoint<SagaOptOutEndpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid() })))
            .Done(c => c.TimeoutFired)
            .Run();

        AssertOptedOut(context);
        Assert.That(context.ErrorMessage, Does.Contain("optedOutSaga".ToLowerInvariant()).IgnoreCase.And.Contain("DisableTimeoutManagement<TSaga>"));
    }

    [Test]
    public async Task Disabling_for_the_endpoint_should_keep_fire_and_forget_timeouts_and_throw_from_the_management_APIs()
    {
        Requires.DelayedDelivery();

        var context = await Scenario.Define<Context>()
            .WithEndpoint<EndpointOptOutEndpoint>(b => b.When(session => session.SendLocal(new StartSaga { CorrelationId = Guid.NewGuid() })))
            .Done(c => c.TimeoutFired)
            .Run();

        AssertOptedOut(context);
        Assert.That(context.ErrorMessage, Does.Contain("disabled for the endpoint"));
    }

    static void AssertOptedOut(Context context)
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(context.TimeoutHadTimeoutHeader, Is.False, "A fire-and-forget timeout carries no timeout headers");
            Assert.That(context.ErrorMessage, Is.Not.Null);
        }
    }

    public class Context : ScenarioContext
    {
        public bool TimeoutFired { get; set; }
        public bool TimeoutHadTimeoutHeader { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class SagaOptOutEndpoint : EndpointConfigurationBuilder
    {
        public SagaOptOutEndpoint() => EndpointSetup<DefaultServer>(c => c.Sagas().DisableTimeoutManagement<OptedOutSaga>());

        [Saga]
        public class OptedOutSaga(Context testContext) : Saga<OptedOutSaga.OptOutSagaData>, IAmStartedByMessages<StartSaga>, IHandleTimeouts<Fired>
        {
            public async Task Handle(StartSaga message, IMessageHandlerContext context)
            {
                try
                {
                    _ = await FindTimeouts<Fired>(_ => true);
                }
                catch (InvalidOperationException e)
                {
                    testContext.ErrorMessage = e.Message;
                }

                await RequestTimeout<Fired>(context, TimeSpan.FromMilliseconds(100));
            }

            public Task Timeout(Fired state, IMessageHandlerContext context)
            {
                testContext.TimeoutHadTimeoutHeader = context.MessageHeaders.ContainsKey("NServiceBus.SagaTimeouts.TimeoutId");
                testContext.TimeoutFired = true;
                return Task.CompletedTask;
            }

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<OptOutSagaData> mapper) =>
                mapper.MapSaga(s => s.CorrelationId).ToMessage<StartSaga>(m => m.CorrelationId);

            public class OptOutSagaData : ContainSagaData
            {
                public Guid CorrelationId { get; set; }
            }
        }
    }

    public class EndpointOptOutEndpoint : EndpointConfigurationBuilder
    {
        public EndpointOptOutEndpoint() => EndpointSetup<DefaultServer>(c => c.Sagas().DisableTimeoutManagement());

        [Saga]
        public class EndpointOptedOutSaga(Context testContext) : Saga<EndpointOptedOutSaga.OptOutSagaData>, IAmStartedByMessages<StartSaga>, IHandleTimeouts<Fired>
        {
            public async Task Handle(StartSaga message, IMessageHandlerContext context)
            {
                try
                {
                    _ = await FindTimeouts<Fired>(_ => true);
                }
                catch (InvalidOperationException e)
                {
                    testContext.ErrorMessage = e.Message;
                }

                await RequestTimeout<Fired>(context, TimeSpan.FromMilliseconds(100));
            }

            public Task Timeout(Fired state, IMessageHandlerContext context)
            {
                testContext.TimeoutHadTimeoutHeader = context.MessageHeaders.ContainsKey("NServiceBus.SagaTimeouts.TimeoutId");
                testContext.TimeoutFired = true;
                return Task.CompletedTask;
            }

            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<OptOutSagaData> mapper) =>
                mapper.MapSaga(s => s.CorrelationId).ToMessage<StartSaga>(m => m.CorrelationId);

            public class OptOutSagaData : ContainSagaData
            {
                public Guid CorrelationId { get; set; }
            }
        }
    }

    public class StartSaga : ICommand
    {
        public Guid CorrelationId { get; set; }
    }

    public class Fired;
}
