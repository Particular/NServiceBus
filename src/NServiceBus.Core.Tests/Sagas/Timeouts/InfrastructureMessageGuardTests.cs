#nullable enable

#pragma warning disable CS0618 // The tests start self-hosted endpoints to observe the receive pipeline

namespace NServiceBus.Core.Tests.Sagas.Timeouts;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using NServiceBus.Features;
using NServiceBus.MessageMutator;
using NServiceBus.Routing;
using NServiceBus.Transport;
using NUnit.Framework;
using TransportOperation = NServiceBus.Transport.TransportOperation;

/// <summary>
/// The infrastructure message marker is only accepted on the infrastructure receiver. On every other queue and endpoint a message that carries it is
/// rejected as unrecoverable before any mutator or handler runs.
/// </summary>
[TestFixture]
public class InfrastructureMessageGuardTests
{
    [SetUp]
    public void SetUp()
    {
        MutatorRan = false;
        HandlerRuns = 0;
        Dispatcher = null;
    }

    [Test]
    public Task Should_reject_the_marker_on_an_endpoint_without_a_persistence() => AssertRejected(_ => { });

    [Test]
    public Task Should_reject_the_marker_on_an_endpoint_with_timeout_management_but_no_control_receiver() =>
        AssertRejected(configuration =>
        {
            configuration.UsePersistence<LearningPersistence>();
            configuration.AddSaga<GuardSaga>();
        });

    [Test]
    public async Task Should_not_touch_business_messages_without_the_marker()
    {
        var directory = NewDirectory();
        try
        {
            var endpoint = await Endpoint.Start(CreateConfiguration(directory, _ => { }));
            try
            {
                await endpoint.SendLocal(new Ping());
                await WaitUntil(() => HandlerRuns == 1);

                Assert.That(MutatorRan, Is.True, "Mutators run for business messages");
            }
            finally
            {
                await endpoint.Stop();
            }
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [Test]
    public async Task The_guard_should_not_allocate_for_a_business_message()
    {
        var guard = new InfrastructureMessageGuardBehavior(null, null, SagaTimeoutReporter.Disabled);
        var message = new IncomingMessage("id", new Dictionary<string, string> { [Headers.MessageId] = "id" }, Array.Empty<byte>());
        var context = new FakeReceiveContext(message);
        Func<NServiceBus.Pipeline.ITransportReceiveContext, Task> next = static _ => Task.CompletedTask;

        // warm up
        for (var i = 0; i < 1000; i++)
        {
            await guard.Invoke(context, next);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100_000; i++)
        {
            _ = guard.Invoke(context, next);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(allocated, Is.LessThan(1024), "The common path is a header lookup and does not allocate");
    }

    static async Task AssertRejected(Action<EndpointConfiguration> configure, CancellationToken cancellationToken = default)
    {
        var directory = NewDirectory();
        try
        {
            var endpoint = await Endpoint.Start(CreateConfiguration(directory, configure), cancellationToken);
            try
            {
                await SendMarkedBusinessMessage(cancellationToken);

                var errorDirectory = Path.Combine(directory, "transport", "error");
                string errorContent = "";
                await WaitUntil(() =>
                {
                    if (!Directory.Exists(errorDirectory))
                    {
                        return false;
                    }

                    errorContent = string.Join("\n", Directory.EnumerateFiles(errorDirectory, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
                    return errorContent.Length > 0;
                }, cancellationToken);

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(errorContent, Does.Contain(nameof(SagaTimeoutControlException)));
                    Assert.That(errorContent, Does.Not.Contain("NServiceBus.Retries"), "No retries for an unrecoverable rejection");
                    Assert.That(MutatorRan, Is.False, "No mutator runs for the rejected message");
                    Assert.That(HandlerRuns, Is.Zero);
                }
            }
            finally
            {
                await endpoint.Stop(cancellationToken);
            }
        }
        finally
        {
            Cleanup(directory);
        }
    }

    static EndpointConfiguration CreateConfiguration(string directory, Action<EndpointConfiguration> configure)
    {
        var configuration = new EndpointConfiguration("GuardEndpoint");
        configuration.UseSerialization<SystemJsonSerializer>();
        configuration.AssemblyScanner().Disable = true;
        configuration.AddHandler<PingHandler>();
        configuration.UseTransport(new LearningTransport { StorageDirectory = Path.Combine(directory, "transport") });
        configuration.SendFailedMessagesTo("error");
        configuration.RegisterMessageMutator(new RecordingMutator());
        configuration.EnableFeature<CaptureDispatcher>();
        configuration.EnableInstallers();
        configure(configuration);
        return configuration;
    }

    static async Task SendMarkedBusinessMessage(CancellationToken cancellationToken = default)
    {
        var headers = new Dictionary<string, string>
        {
            [Headers.MessageId] = Guid.NewGuid().ToString(),
            [Headers.EnclosedMessageTypes] = typeof(Ping).AssemblyQualifiedName!,
            [Headers.ContentType] = "application/json",
            [Headers.InfrastructureMessage] = "true"
        };
        var message = new OutgoingMessage(headers[Headers.MessageId], headers, Encoding.UTF8.GetBytes("{}"));
        await Dispatcher!.Dispatch(new TransportOperations(new TransportOperation(message, new UnicastAddressTag("GuardEndpoint"))), new TransportTransaction(), cancellationToken);
    }

    static async Task WaitUntil(Func<bool> condition, CancellationToken cancellationToken = default)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(50, cancellationToken);
        }

        Assert.That(condition(), Is.True, "The expected state was not reached in time");
    }

    static string NewDirectory() => Path.Combine(Path.GetTempPath(), "infrastructure-guard", Guid.NewGuid().ToString("N"));

    static void Cleanup(string directory)
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }
    }

    static volatile bool MutatorRan;
    static int HandlerRuns;
    static IMessageDispatcher? Dispatcher;

    sealed class RecordingMutator : IMutateIncomingTransportMessages, IMutateIncomingMessages
    {
        public Task MutateIncoming(MutateIncomingTransportMessageContext context)
        {
            MutatorRan = true;
            return Task.CompletedTask;
        }

        public Task MutateIncoming(MutateIncomingMessageContext context)
        {
            MutatorRan = true;
            return Task.CompletedTask;
        }
    }

    sealed class CaptureDispatcher : Feature
    {
        protected override void Setup(FeatureConfigurationContext context) => context.RegisterStartupTask(sp => new Capture(sp.GetRequiredService<IMessageDispatcher>()));

        sealed class Capture(IMessageDispatcher dispatcher) : FeatureStartupTask
        {
            protected override Task OnStart(IMessageSession session, CancellationToken cancellationToken = default)
            {
                Dispatcher = dispatcher;
                return Task.CompletedTask;
            }

            protected override Task OnStop(IMessageSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;
        }
    }

    sealed class FakeReceiveContext(IncomingMessage message) : NServiceBus.Pipeline.ITransportReceiveContext
    {
        public IncomingMessage Message { get; } = message;

        public Extensibility.ContextBag Extensions { get; } = new();

        public IServiceProvider Builder => throw new NotSupportedException();

        public CancellationToken CancellationToken => CancellationToken.None;
    }

    public sealed class Ping : IMessage;

    sealed class PingHandler : IHandleMessages<Ping>
    {
        public Task Handle(Ping message, IMessageHandlerContext context)
        {
            Interlocked.Increment(ref HandlerRuns);
            return Task.CompletedTask;
        }
    }

    sealed class GuardSaga : Saga<GuardSaga.State>, IAmStartedByMessages<Ping>
    {
        public Task Handle(Ping message, IMessageHandlerContext context) => Task.CompletedTask;

        protected override void ConfigureHowToFindSaga(SagaPropertyMapper<State> mapper) => mapper.MapSaga(s => s.Key).ToMessage<Ping>(_ => "key");

        public sealed class State : ContainSagaData
        {
            public string Key { get; set; } = "";
        }
    }
}
