namespace NServiceBus.AcceptanceTests.Core.OpenTelemetry.Traces;

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NServiceBus.AcceptanceTesting;
using NServiceBus.AcceptanceTests.EndpointTemplates;
using NServiceBus.Extensibility;
using NServiceBus.Features;
using NServiceBus.Pipeline;
using NUnit.Framework;

public class When_incoming_message_has_trace_inside_envelope : OpenTelemetryAcceptanceTest
{
    const string EnvelopePrefix = "envelope.";

    static readonly string[] TraceHeaders =
    [
        Headers.NServiceBusDiagnosticsTraceParent,
        Headers.DiagnosticsTraceParent,
        Headers.DiagnosticsTraceState,
        Headers.DiagnosticsBaggage
    ];

    [Test]
    public async Task Should_continue_the_trace_from_the_unwrapped_headers()
    {
        await Scenario.Define<Context>()
            .WithEndpoint<EndpointWithEnvelope>(b => b.When(session => session.SendLocal(new EnvelopedMessage())))
            .Run();

        var sendActivity = NServiceBusActivityListener.CompletedActivities.GetSendMessageActivities().Single();
        var receiveActivity = NServiceBusActivityListener.CompletedActivities.GetReceiveMessageActivities().Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(receiveActivity.ParentId, Is.EqualTo(sendActivity.Id), "the trace context is only inside the envelope");
            Assert.That(receiveActivity.TraceId, Is.EqualTo(sendActivity.TraceId));
        }
    }

    public class Context : ScenarioContext;

    public class EndpointWithEnvelope : EndpointConfigurationBuilder
    {
        public EndpointWithEnvelope() => EndpointSetup<DefaultServer>(c =>
        {
            c.Pipeline.Register(new MoveTraceHeadersIntoEnvelopeBehavior(), "Moves the trace context headers into the envelope");
            c.EnableFeature<EnvelopeFeature>();
        });

        [Handler]
        public class MessageHandler(Context testContext) : IHandleMessages<EnvelopedMessage>
        {
            public Task Handle(EnvelopedMessage message, IMessageHandlerContext context)
            {
                testContext.MarkAsCompleted();
                return Task.CompletedTask;
            }
        }
    }

    // Simulates an envelope format that carries the trace context inside the envelope, not as transport headers.
    class MoveTraceHeadersIntoEnvelopeBehavior : Behavior<IDispatchContext>
    {
        public override Task Invoke(IDispatchContext context, Func<Task> next)
        {
            foreach (var operation in context.Operations)
            {
                var headers = operation.Message.Headers;
                foreach (var header in TraceHeaders)
                {
                    if (headers.Remove(header, out var value))
                    {
                        headers[EnvelopePrefix + header] = value;
                    }
                }
            }

            return next();
        }
    }

    class TraceContextEnvelopeHandler : IEnvelopeHandler
    {
        public Dictionary<string, string> UnwrapEnvelope(string nativeMessageId, IDictionary<string, string> incomingHeaders, ReadOnlySpan<byte> incomingBody, ContextBag extensions, IBufferWriter<byte> bodyWriter)
        {
            if (!incomingHeaders.Keys.Any(key => key.StartsWith(EnvelopePrefix, StringComparison.Ordinal)))
            {
                return null;
            }

            bodyWriter.Write(incomingBody);
            return incomingHeaders.ToDictionary(
                header => header.Key.StartsWith(EnvelopePrefix, StringComparison.Ordinal) ? header.Key[EnvelopePrefix.Length..] : header.Key,
                header => header.Value);
        }
    }

    class EnvelopeFeature : Feature
    {
        protected override void Setup(FeatureConfigurationContext context) => context.AddEnvelopeHandler<TraceContextEnvelopeHandler>();
    }

    public class EnvelopedMessage : IMessage;
}
