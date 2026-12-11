#nullable enable

namespace NServiceBus.Core.Tests.Sagas.Timeouts;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NServiceBus.Sagas;
using NUnit.Framework;

[TestFixture]
public class SagaTimeoutStartupTaskTests
{
    [Test]
    public async Task Should_opt_sagas_out_that_the_persistence_cannot_manage()
    {
        var management = new SagaTimeoutManagement(true, false, new HashSet<Type>());
        var check = new FakeCheck { Result = new Dictionary<Type, string> { [typeof(Data)] = "the timeouts table is missing" } };

        await CreateTask(management, [SagaMetadata.Create<TestSaga>()], check).StartForTest();

        Assert.That(management.GetUnavailableReason(typeof(TestSaga), typeof(Data)), Does.Contain("the timeouts table is missing"));
    }

    [Test]
    public void Should_fail_for_a_flagged_saga_on_a_persistence_without_support()
    {
        var management = new SagaTimeoutManagement(false, false, new HashSet<Type>());
        var metadata = SagaMetadata.Create<TestSaga>();
        metadata.UsesTimeoutManagementApis = true;

        var exception = Assert.ThrowsAsync<InvalidOperationException>(() => CreateTask(management, [metadata], null).StartForTest())!;

        Assert.That(exception.Message, Does.Contain(typeof(TestSaga).FullName).And.Contain("does not support timeout management"));
    }

    [Test]
    public void Should_fail_for_a_flagged_saga_that_is_opted_out()
    {
        var management = new SagaTimeoutManagement(true, false, new HashSet<Type> { typeof(TestSaga) });
        var metadata = SagaMetadata.Create<TestSaga>();
        metadata.UsesTimeoutManagementApis = true;

        var exception = Assert.ThrowsAsync<InvalidOperationException>(() => CreateTask(management, [metadata], null).StartForTest())!;

        Assert.That(exception.Message, Does.Contain("DisableTimeoutManagement<TSaga>"));
    }

    [Test]
    public async Task Should_not_fail_for_a_saga_that_is_not_flagged()
    {
        var management = new SagaTimeoutManagement(false, false, new HashSet<Type>());

        await CreateTask(management, [SagaMetadata.Create<TestSaga>()], null).StartForTest();

        Assert.Pass();
    }

    static SagaTimeoutStartupTask CreateTask(SagaTimeoutManagement management, SagaMetadata[] metadata, ISagaTimeoutStartupCheck? check)
    {
        var sagas = new SagaMetadataCollection();
        sagas.AddRange(metadata);
        return new SagaTimeoutStartupTask(management, sagas, check, true, TransportTransactionMode.ReceiveOnly, NullLogger<SagaTimeoutStartupTask>.Instance);
    }

    class FakeCheck : ISagaTimeoutStartupCheck
    {
        public IReadOnlyDictionary<Type, string> Result { get; set; } = new Dictionary<Type, string>();

        public Task<IReadOnlyDictionary<Type, string>> FindUnmanageableSagas(IReadOnlyCollection<Type> sagaDataTypes, CancellationToken cancellationToken = default) => Task.FromResult(Result);
    }

    public class TestSaga : Saga<Data>, IAmStartedByMessages<StartMessage>
    {
        public Task Handle(StartMessage message, IMessageHandlerContext context) => Task.CompletedTask;

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<Data> mapper) => mapper.MapSaga(s => s.Key).ToMessage<StartMessage>(m => m.Key);
    }

    public class Data : ContainSagaData
    {
        public string Key { get; set; } = "";
    }

    public class StartMessage
    {
        public string Key { get; set; } = "";
    }
}

static class StartupTaskTestExtensions
{
    // OnStart is protected, so the task is started through the public feature startup task surface.
    public static Task StartForTest(this SagaTimeoutStartupTask task, CancellationToken cancellationToken = default) => task.PerformStartup(null!, cancellationToken);
}
