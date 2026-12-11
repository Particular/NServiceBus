namespace NServiceBus.Benchmarks;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Extensibility;
using Microsoft.Extensions.DependencyInjection;
using Pipeline;
using Routing;
using Transport;

// Measures one routing context with one unicast strategy through RoutingToDispatchConnector. The wrapper copies the headers and body, so the measurement is the seam, not a format.
[MemoryDiagnoser]
public class RoutingToDispatchConnectorBenchmarks
{
    [GlobalSetup]
    public void Setup()
    {
#if ENVELOPE
        var withoutWrappers = new EnvelopeComponent.Settings();
        registeredNoDecision = new RoutingToDispatchConnector(null!, new EnvelopeWrapperRegistry(withoutWrappers), new ServiceCollection().BuildServiceProvider());

        var withWrapper = new EnvelopeComponent.Settings();
        withWrapper.AddEnvelopeWrapper<CopyingWrapper>();
        wrapEverySend = new RoutingToDispatchConnector(null!, new EnvelopeWrapperRegistry(withWrapper), new ServiceCollection().BuildServiceProvider());
#endif
        noRegistry = new RoutingToDispatchConnector(null!);
    }

    [Benchmark(Baseline = true)]
    public Task NoWrapperLookup() => noRegistry.Invoke(CreateContext(), Next);

#if ENVELOPE
    [Benchmark]
    public Task WrapperRegisteredNoDecision() => registeredNoDecision.Invoke(CreateContext(), Next);

    [Benchmark]
    public Task WrapEverySend() => wrapEverySend.Invoke(CreateContext(decide: true), Next);
#endif

    static RoutingContext CreateContext(bool decide = false)
    {
        var headers = new Dictionary<string, string> { [Headers.MessageIntent] = nameof(MessageIntent.Send), [Headers.MessageId] = "6f1c" };
        var message = new OutgoingMessage("6f1c", headers, Body);
        var context = new RoutingContext(message, new UnicastRoutingStrategy("Billing"), null!);
#if ENVELOPE
        if (decide)
        {
            context.Set(EnvelopeWrapDecision.ContextBagKey, new EnvelopeWrapDecision("6f1c", EnvelopeFormat.Create(typeof(CopyingWrapper).FullName!, "")));
        }
#endif
        return context;
    }

    static readonly Func<IDispatchContext, Task> Next = _ => Task.CompletedTask;
    static readonly ReadOnlyMemory<byte> Body = "{\"OrderId\":\"6f1c\"}"u8.ToArray();

    RoutingToDispatchConnector noRegistry;
#if ENVELOPE
    RoutingToDispatchConnector registeredNoDecision;
    RoutingToDispatchConnector wrapEverySend;
#endif

#if ENVELOPE
    public sealed class CopyingWrapper : IEnvelopeWrapper
    {
        public WrappedEnvelope WrapEnvelope(TransportOperation operation, string options, ContextBag extensions) =>
            new(new Dictionary<string, string>(operation.Message.Headers), operation.Message.Body.ToArray());
    }
#endif
}