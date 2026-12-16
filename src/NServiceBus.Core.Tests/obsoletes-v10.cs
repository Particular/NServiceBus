// =============================================================================
// EVERYTHING IN THIS FILE IS TEMPORARY AND WILL BE REMOVED IN v11, together with
// the V11BehaviorSwitch block in NServiceBus.Core/obsoletes-v10.cs.
// =============================================================================

namespace NServiceBus.Core.Tests
{
    using System;
    using NUnit.Framework;
    using NUnit.Framework.Interfaces;

    // Runs the test with the NServiceBus.Core.OpenTelemetry.UseV11Behavior AppContext switch enabled, i.e. with
    // the OpenTelemetry defaults of v11. In v11 these defaults are the only behavior: delete this attribute and
    // remove it from the tests that use it.
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, Inherited = true)]
    public sealed class OpenTelemetryV11DefaultsAttribute : Attribute, ITestAction
    {
        public ActionTargets Targets => ActionTargets.Test;

        public void BeforeTest(ITest test) => Set(true);

        public void AfterTest(ITest test) => Set(false);

        static void Set(bool enabled)
        {
            AppContext.SetSwitch(V11BehaviorSwitch.UseV11BehaviorSwitchName, enabled);
            V11BehaviorSwitch.ResetUseV11Behavior();
        }
    }
}

namespace NServiceBus.Core.Tests.Reliability.Outbox
{
    using System;
    using System.Collections.Immutable;
    using System.Diagnostics;
    using System.Threading.Tasks;
    using System.Linq;
    using NServiceBus.Outbox;
    using NServiceBus.Routing;
    using NServiceBus.Transport;
    using NUnit.Framework;
    using TransportOperation = NServiceBus.Transport.TransportOperation;

    public partial class TransportReceiveToPhysicalMessageConnectorTests
    {
        // Covers the pre-v11 name of the outbox deduplication span tag. In v11 the snake_case name is the only one:
        // delete this test. Should_add_snake_case_outbox_span_tag_when_deduplicating covers the v11 name.
        [Test]
        public async Task Should_add_outbox_span_tag_when_deduplicating()
        {
            string messageId = Guid.NewGuid().ToString();
            fakeOutbox.ExistingMessage = new OutboxMessage(messageId, Array.Empty<NServiceBus.Outbox.TransportOperation>());
            var context = CreateContext(fakeBatchPipeline, messageId);

            using var pipelineActivity = new Activity("test activity");
            pipelineActivity.Start();
            context.Extensions.SetIncomingPipelineActivity(pipelineActivity);

            await Invoke(context);

            Assert.That(pipelineActivity.TagObjects.ToImmutableDictionary()["nservicebus.outbox.deduplicate-message"], Is.EqualTo(true));
        }

        [Test]
        public async Task Should_add_batch_dispatch_events_when_sending_batched_messages()
        {
            var context = CreateContext(fakeBatchPipeline, Guid.NewGuid().ToString());

            using var pipelineActivity = new Activity("test activity");
            pipelineActivity.Start();
            context.Extensions.SetIncomingPipelineActivity(pipelineActivity);

            await Invoke(context, c =>
            {
                var batchedSends = c.Extensions.Get<PendingTransportOperations>();
                batchedSends.AddRange([
                    new TransportOperation(new OutgoingMessage(Guid.NewGuid().ToString(), [], Array.Empty<byte>()), new UnicastAddressTag("destination")),
                    new TransportOperation(new OutgoingMessage(Guid.NewGuid().ToString(), [], Array.Empty<byte>()), new UnicastAddressTag("destination")),
                    new TransportOperation(new OutgoingMessage(Guid.NewGuid().ToString(), [], Array.Empty<byte>()), new UnicastAddressTag("destination"))
                ]);
                return Task.CompletedTask;
            });

            var startDispatcherActivityEvents = pipelineActivity.Events.Where(e => e.Name == "Start dispatching").ToArray();
            Assert.That(startDispatcherActivityEvents, Has.Length.EqualTo(1));
            Assert.That(startDispatcherActivityEvents.Single().Tags.ToImmutableDictionary()["message-count"], Is.EqualTo(3));
            Assert.That(pipelineActivity.Events.Count(e => e.Name == "Finished dispatching"), Is.EqualTo(1));
        }

        // In v11 the dispatching events are gone: delete this test together with the one above and the
        // V11BehaviorSwitch block in NServiceBus.Core/obsoletes-v10.cs.
        [Test]
        [OpenTelemetryV11Defaults]
        public async Task Should_not_add_batch_dispatch_events_when_sending_batched_messages()
        {
            var context = CreateContext(fakeBatchPipeline, Guid.NewGuid().ToString());

            using var pipelineActivity = new Activity("test activity");
            pipelineActivity.Start();
            context.Extensions.SetIncomingPipelineActivity(pipelineActivity);

            await Invoke(context, c =>
            {
                var batchedSends = c.Extensions.Get<PendingTransportOperations>();
                batchedSends.Add(new TransportOperation(new OutgoingMessage(Guid.NewGuid().ToString(), [], Array.Empty<byte>()), new UnicastAddressTag("destination")));
                return Task.CompletedTask;
            });

            Assert.That(pipelineActivity.Events, Is.Empty);
        }
    }
}

namespace NServiceBus.Core.Tests.Pipeline
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Linq;
    using System.Threading.Tasks;
    using Microsoft.Extensions.DependencyInjection;
    using NServiceBus.Extensibility;
    using NServiceBus.Transport;
    using NUnit.Framework;

    public partial class MainPipelineExecutorTests
    {
        partial class When_activity_listener_registered
        {
            // Covers the pre-v11 Ok status on a successful incoming pipeline. In v11 the status is left unset, as the
            // OpenTelemetry trace API asks of instrumentation libraries: delete this test.
            // Should_leave_status_unset_on_activity_when_pipeline_successful covers the v11 behavior.
            [Test]
            public async Task Should_set_ok_status_on_activity_when_pipeline_successful()
            {
                var receivePipeline = new ActivityTrackingReceivePipeline();
                var serviceCollection = new ServiceCollection();
                await using var serviceProvider = serviceCollection.BuildServiceProvider();
                var executor = CreateMainPipelineExecutor(serviceProvider, receivePipeline);
                await executor.Invoke(CreateMessageContext());

                Assert.That(receivePipeline.PipelineAcitivty.Status, Is.EqualTo(ActivityStatusCode.Ok));
            }

            [Test]
            public async Task Should_parent_on_the_transport_span_in_the_context_bag_and_link_the_sender()
            {
                var sendActivity = CreateCompletedActivity("send activity");
                var transportActivity = CreateCompletedActivity("transport process activity");
                var receivePipeline = new ActivityTrackingReceivePipeline();
                var serviceCollection = new ServiceCollection();
                await using var serviceProvider = serviceCollection.BuildServiceProvider();
                var executor = CreateMainPipelineExecutor(serviceProvider, receivePipeline);

                await executor.Invoke(CreateMessageContextWithTransportActivity(sendActivity, transportActivity));

                var activity = receivePipeline.PipelineAcitivty;
                Assert.That(activity, Is.Not.Null, "should create activity for receive pipeline");
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(activity.ParentId, Is.EqualTo(transportActivity.Id), "should use the transport span as parent, not the sender span");
                    Assert.That(activity.Links.Single().Context.SpanId, Is.EqualTo(sendActivity.SpanId), "should link to the sender span");
                    Assert.That(activity.DisplayName, Is.EqualTo("process message"));
                }
            }

            [Test]
            [OpenTelemetryV11Defaults]
            public async Task Should_ignore_the_transport_span_in_the_context_bag_with_v11_behavior()
            {
                var sendActivity = CreateCompletedActivity("send activity");
                var transportActivity = CreateCompletedActivity("transport process activity");
                var receivePipeline = new ActivityTrackingReceivePipeline();
                var serviceCollection = new ServiceCollection();
                await using var serviceProvider = serviceCollection.BuildServiceProvider();
                var executor = CreateMainPipelineExecutor(serviceProvider, receivePipeline);

                await executor.Invoke(CreateMessageContextWithTransportActivity(sendActivity, transportActivity));

                var activity = receivePipeline.PipelineAcitivty;
                Assert.That(activity, Is.Not.Null, "should create activity for receive pipeline");
                Assert.That(activity.ParentId, Is.EqualTo(sendActivity.Id), "with the v11 switch a transport makes its span Activity.Current instead");
            }

            static MessageContext CreateMessageContextWithTransportActivity(Activity sendActivity, Activity transportActivity)
            {
                var transportContext = new ContextBag();
                transportContext.Set(transportActivity);
                var messageHeaders = new Dictionary<string, string> { { Headers.NServiceBusDiagnosticsTraceParent, sendActivity.Id } };
                return new MessageContext(Guid.NewGuid().ToString(), messageHeaders, Array.Empty<byte>(), new TransportTransaction(), "receiver", transportContext);
            }

            static Activity CreateCompletedActivity(string activityName)
            {
                var activity = new Activity(activityName);
                activity.SetIdFormat(ActivityIdFormat.W3C);
                activity.Start();
                activity.Stop();
                return activity;
            }
        }
    }
}

namespace NServiceBus.Core.Tests.Recoverability
{
    using System.Diagnostics;
    using NServiceBus.Transport;

    public partial class RecoverabilityExecutorTests
    {
        sealed partial class ThrowingEnricherActivityFactory
        {
            public Activity LegacyStartIncomingPipelineActivity(IncomingMessage message, Activity transportActivity) => inner.LegacyStartIncomingPipelineActivity(message, transportActivity);
        }
    }
}
