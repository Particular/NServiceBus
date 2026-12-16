namespace NServiceBus.Core.Tests.Sagas;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NServiceBus.Extensibility;
using NServiceBus.Persistence;
using NServiceBus.Pipeline;
using NServiceBus.Sagas;
using NServiceBus.Testing;
using NServiceBus.Unicast.Messages;
using NUnit.Framework;
using OpenTelemetry;

[TestFixture]
[NonParallelizable]
public class SagaPersistenceBehaviorSagaTypeHeaderTests
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task Should_not_invoke_a_saga_that_the_saga_type_header_does_not_target(bool reflectionEnabled)
    {
        using var _ = ReflectionEnabledSwitch.Set(reflectionEnabled);

        var invocation = await Invoke(new SagaThatStartsFromReply(), typeof(SagaThatSentRequest).AssemblyQualifiedName!);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(invocation.NextInvoked, Is.False);
            Assert.That(invocation.Persister.LoadedSagaDataTypes, Is.Empty);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Should_not_invoke_a_saga_that_the_saga_type_header_with_another_assembly_version_does_not_target(bool reflectionEnabled)
    {
        using var _ = ReflectionEnabledSwitch.Set(reflectionEnabled);

        var sagaType = typeof(SagaThatSentRequest);
        var invocation = await Invoke(new SagaThatStartsFromReply(), $"{sagaType.FullName}, {sagaType.Assembly.GetName().Name}, Version=9.9.9.9, Culture=neutral, PublicKeyToken=null");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(invocation.NextInvoked, Is.False);
            Assert.That(invocation.Persister.LoadedSagaDataTypes, Is.Empty);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Should_invoke_the_saga_that_the_saga_type_header_targets(bool reflectionEnabled)
    {
        using var _ = ReflectionEnabledSwitch.Set(reflectionEnabled);

        var invocation = await Invoke(new SagaThatSentRequest(), typeof(SagaThatSentRequest).AssemblyQualifiedName!);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(invocation.NextInvoked, Is.True);
            Assert.That(invocation.Persister.LoadedSagaDataTypes, Is.EqualTo(new[] { typeof(SagaThatSentRequest.RequestSagaData) }));
        }
    }

    [Test]
    public async Task Should_load_saga_type_from_an_ambiguous_header_and_skip_the_saga_it_does_not_target_when_reflection_is_enabled()
    {
        using var _ = ReflectionEnabledSwitch.Set(true);

        var invocation = await Invoke(new SagaThatStartsFromReply(), typeof(SagaThatSentRequest).AssemblyQualifiedName!, CopyOfSagaThatSentRequest());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(invocation.NextInvoked, Is.False);
            Assert.That(invocation.Persister.LoadedSagaDataTypes, Is.Empty);
        }
    }

    [Test]
    public async Task Should_fall_back_to_the_current_saga_for_an_ambiguous_header_when_reflection_is_disabled()
    {
        using var _ = ReflectionEnabledSwitch.Set(false);

        var invocation = await Invoke(new SagaThatStartsFromReply(), typeof(SagaThatSentRequest).AssemblyQualifiedName!, CopyOfSagaThatSentRequest());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(invocation.NextInvoked, Is.True);
            Assert.That(invocation.Persister.LoadedSagaDataTypes, Is.EqualTo(new[] { typeof(SagaThatStartsFromReply.ReplySagaData) }));
        }
    }

    [Test]
    public void Should_load_saga_type_from_header_when_reflection_is_enabled()
    {
        using var _ = ReflectionEnabledSwitch.Set(true);

        Assert.That(SagaPersistenceBehavior.LoadSagaTypeFromHeader(typeof(UnregisteredSaga).AssemblyQualifiedName!), Is.EqualTo(typeof(UnregisteredSaga)));
    }

    [Test]
    public void Should_not_load_saga_type_from_header_when_reflection_is_disabled()
    {
        using var _ = ReflectionEnabledSwitch.Set(false);

        Assert.That(SagaPersistenceBehavior.LoadSagaTypeFromHeader(typeof(UnregisteredSaga).AssemblyQualifiedName!), Is.Null);
    }

    static async Task<Invocation> Invoke(Saga saga, string sagaTypeHeader, SagaMetadata additionalSagaMetadata = null, CancellationToken cancellationToken = default)
    {
        var sagaMetadataCollection = new SagaMetadataCollection
        {
            SagaMetadata.Create<SagaThatSentRequest>(),
            SagaMetadata.Create<SagaThatStartsFromReply>()
        };

        if (additionalSagaMetadata is not null)
        {
            sagaMetadataCollection.Add(additionalSagaMetadata);
        }

        var persister = new RecordingSagaPersister();
        using var meterFactory = new TestMeterFactory();
        await using var serviceProvider = new ServiceCollection().BuildServiceProvider();
        var behavior = new SagaPersistenceBehavior(persister, new GuidSagaIdGenerator(), sagaMetadataCollection, serviceProvider, new PipelineMetrics(meterFactory, "queue", "discriminator"));

        var context = new TestableInvokeHandlerContext
        {
            CancellationToken = cancellationToken,
            MessageHandler = new MessageHandler { HandlerType = saga.GetType(), Instance = saga },
            MessageBeingHandled = new Reply(),
            MessageMetadata = new MessageMetadata(typeof(Reply), [typeof(Reply)]),
            Headers = new Dictionary<string, string>
            {
                [Headers.SagaType] = sagaTypeHeader,
                [Headers.SagaId] = Guid.NewGuid().ToString()
            }
        };

        var invocation = new Invocation(persister);
        await behavior.Invoke(context, _ =>
        {
            invocation.NextInvoked = true;
            return Task.CompletedTask;
        });

        return invocation;
    }

    static SagaMetadata CopyOfSagaThatSentRequest() =>
        SagaTypesInAnotherLoadContext.CreateMetadata(SagaTypesInAnotherLoadContext.GetCopyOf(typeof(SagaThatSentRequest)));

    sealed class Invocation(RecordingSagaPersister persister)
    {
        public RecordingSagaPersister Persister { get; } = persister;
        public bool NextInvoked { get; set; }
    }

    public class Reply : IMessage
    {
        public string CorrelationId { get; set; }
    }

    public class StartRequest : IMessage
    {
        public string CorrelationId { get; set; }
    }

    public class SagaThatSentRequest : Saga<SagaThatSentRequest.RequestSagaData>, IAmStartedByMessages<StartRequest>, IHandleMessages<Reply>
    {
        public Task Handle(StartRequest message, IMessageHandlerContext context) => Task.CompletedTask;

        public Task Handle(Reply message, IMessageHandlerContext context) => Task.CompletedTask;

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<RequestSagaData> mapper) =>
            mapper.MapSaga(s => s.CorrelationId)
                .ToMessage<StartRequest>(m => m.CorrelationId)
                .ToMessage<Reply>(m => m.CorrelationId);

        public class RequestSagaData : ContainSagaData
        {
            public string CorrelationId { get; set; }
        }
    }

    public class SagaThatStartsFromReply : Saga<SagaThatStartsFromReply.ReplySagaData>, IAmStartedByMessages<Reply>
    {
        public Task Handle(Reply message, IMessageHandlerContext context) => Task.CompletedTask;

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<ReplySagaData> mapper) =>
            mapper.MapSaga(s => s.CorrelationId).ToMessage<Reply>(m => m.CorrelationId);

        public class ReplySagaData : ContainSagaData
        {
            public string CorrelationId { get; set; }
        }
    }

    public class UnregisteredSaga : Saga<UnregisteredSaga.UnregisteredSagaData>, IAmStartedByMessages<Reply>
    {
        public Task Handle(Reply message, IMessageHandlerContext context) => Task.CompletedTask;

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<UnregisteredSagaData> mapper) =>
            mapper.MapSaga(s => s.CorrelationId).ToMessage<Reply>(m => m.CorrelationId);

        public class UnregisteredSagaData : ContainSagaData
        {
            public string CorrelationId { get; set; }
        }
    }

    sealed class GuidSagaIdGenerator : ISagaIdGenerator
    {
        public Guid Generate(SagaIdGeneratorContext context) => Guid.NewGuid();
    }

    sealed class RecordingSagaPersister : ISagaPersister
    {
        public List<Type> LoadedSagaDataTypes { get; } = [];

        public Task<TSagaData> Get<TSagaData>(Guid sagaId, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
            where TSagaData : class, IContainSagaData
        {
            LoadedSagaDataTypes.Add(typeof(TSagaData));
            var sagaData = Activator.CreateInstance<TSagaData>();
            sagaData.Id = sagaId;
            return Task.FromResult(sagaData);
        }

        public Task<TSagaData> Get<TSagaData>(string propertyName, object propertyValue, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default)
            where TSagaData : class, IContainSagaData
        {
            LoadedSagaDataTypes.Add(typeof(TSagaData));
            return Task.FromResult(default(TSagaData));
        }

        public Task Save(IContainSagaData sagaData, SagaCorrelationProperty correlationProperty, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task Update(IContainSagaData sagaData, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task Complete(IContainSagaData sagaData, ISynchronizedStorageSession session, ContextBag context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
