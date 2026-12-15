#nullable enable

namespace NServiceBus.Core.Tests.OpenTelemetry;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Helpers;
using NServiceBus.Extensibility;
using NServiceBus.Transport;
using NUnit.Framework;

// Covers LegacyTransportParentSpan: while V11BehaviorSwitch is off, an Activity in the receive ContextBag is the
// parent of the incoming message span, as in v10.2. In v11: delete this file together with LegacyTransportParentSpan
// in obsoletes-v10.cs.
[TestFixture]
public class LegacyTransportParentSpanTests
{
    readonly ActivityFactory activityFactory = new(new InstrumentationOptions());

    TestingActivityListener nsbActivityListener;

    [SetUp]
    public void SetUp() => nsbActivityListener = TestingActivityListener.SetupNServiceBusDiagnosticListener();

    [TearDown]
    public void TearDown() => nsbActivityListener.Dispose();

    [Test]
    public void Default_parents_on_the_transport_span_and_links_the_sender()
    {
        var sendActivity = CreateCompletedActivity("send activity");
        var transportActivity = CreateCompletedActivity("transport process activity");

        var activity = activityFactory.StartIncomingPipelineActivity(CreateMessageContext(sendActivity, transportActivity));

        Assert.That(activity, Is.Not.Null, "should create activity for receive pipeline");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(activity.ParentId, Is.EqualTo(transportActivity.Id), "should use the transport span as parent, not the sender span");
            Assert.That(activity.Links.Single().Context.SpanId, Is.EqualTo(sendActivity.SpanId), "should link to the sender span");
        }
    }

    [Test]
    [OpenTelemetryV11Defaults]
    public void V11_ignores_the_transport_span()
    {
        var sendActivity = CreateCompletedActivity("send activity");
        var transportActivity = CreateCompletedActivity("transport process activity");

        var activity = activityFactory.StartIncomingPipelineActivity(CreateMessageContext(sendActivity, transportActivity));

        Assert.That(activity, Is.Not.Null, "should create activity for receive pipeline");
        Assert.That(activity.ParentId, Is.EqualTo(sendActivity.Id), "with the v11 switch a transport makes its span Activity.Current instead");
    }

    static MessageContext CreateMessageContext(Activity sendActivity, Activity transportActivity)
    {
        var transportContext = new ContextBag();
        transportContext.Set(transportActivity);
        var messageHeaders = new Dictionary<string, string> { { Headers.NServiceBusDiagnosticsTraceParent, sendActivity.Id! } };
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
