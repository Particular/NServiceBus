#nullable enable

namespace NServiceBus;

using System.Diagnostics;
using Pipeline;
using Transport;

sealed class ActivityFactory(InstrumentationOptions options) : IActivityFactory
{
    public InstrumentationOptions Options { get; } = options;

    public Activity? StartIncomingPipelineActivity(MessageContext context)
    {
        // CreateActivity is a no-op if there are no listeners but we are doing a fast path check
        // here nonetheless to avoid having to parse headers, access the extension bag, etc.
        if (!ActivitySources.Main.HasListeners())
        {
            return null;
        }

        Activity? activity;
        var incomingTraceParentExists = context.Headers.TryGetValue(Headers.DiagnosticsTraceParent, out var sendSpanId);
        var activityContextCreatedFromIncomingTraceParent = ActivityContext.TryParse(sendSpanId, null, out var sendSpanContext);
        var senderContextExists = incomingTraceParentExists && activityContextCreatedFromIncomingTraceParent;
        var startNewTrace = false;

        if (context.Extensions.TryGet<Activity>(out var transportActivity)) // attach to transport span but link receive pipeline span to send pipeline span
        {
            ActivityLink[]? links = null;
            if (incomingTraceParentExists && sendSpanId != transportActivity.Id)
            {
                if (activityContextCreatedFromIncomingTraceParent)
                {
                    links = [new ActivityLink(sendSpanContext)];
                }
            }

            activity = ActivitySources.Main.CreateActivity(name: ActivityNames.IncomingMessageActivityName,
                ActivityKind.Consumer, transportActivity.Context, links: links, idFormat: ActivityIdFormat.W3C);
        }
        else if (senderContextExists) // otherwise directly create child from logical send
        {
            startNewTrace = context.Headers.TryGetValue(Headers.StartNewTrace, out var shouldStartNewTrace)
                            && shouldStartNewTrace?.Equals(bool.TrueString) is true;
            if (startNewTrace)
            {
                // create a new trace or root activity
                ActivityLink[] links = [new ActivityLink(sendSpanContext)];
                //null the current activity so that the new one is created as root https://github.com/dotnet/runtime/issues/65528#issuecomment-2613486896
                Activity.Current = null;
                // CreateActivity instead of StartActivity: the activity is started below, and starting it twice makes Activity throw and swallow exceptions
                activity = ActivitySources.Main.CreateActivity(name: ActivityNames.IncomingMessageActivityName, ActivityKind.Consumer, parentContext: default, tags: null, links: links, idFormat: ActivityIdFormat.W3C);
            }
            else
            {
                // no new trace was requested, so start a child trace
                ActivityContext.TryParse(sendSpanId, null, true, out var remoteParentActivityContext);
                activity = ActivitySources.Main.CreateActivity(name: ActivityNames.IncomingMessageActivityName, ActivityKind.Consumer, remoteParentActivityContext);
            }
        }
        else // otherwise start new trace
        {
            // No NServiceBus trace context on the message, so there is nothing for NServiceBus to
            // propagate from the headers: trace state and baggage are only meaningful together with
            // a trace parent. The span adopts Activity.Current as parent, if available, and inherits
            // whatever trace state and baggage that activity carries through the parent chain.
            activity = ActivitySources.Main.CreateActivity(name: ActivityNames.IncomingMessageActivityName, ActivityKind.Consumer);
        }

        if (activity is null)
        {
            return null;
        }

        activity.DisplayName = ActivityDisplayNames.ProcessMessage;
        // The id format can only be set on an activity that has not started yet. It is forced to W3C
        // so an ambient hierarchical activity does not leak its format into the trace headers.
        activity.SetIdFormat(ActivityIdFormat.W3C);
        activity.AddTag(ActivityTags.NativeMessageId, context.NativeMessageId);

        ActivityDecorator.PromoteHeadersToTags(activity, context.Headers);

        // Start before reading the headers: Activity.Parent is only assigned by Start(), and the
        // baggage propagation below skips keys the parent chain already carries.
        activity.Start();

        if (senderContextExists)
        {
            // The message carries NServiceBus trace context, so the trace state and baggage headers
            // that travel with it are NServiceBus' responsibility.
            if (!startNewTrace)
            {
                // Trace state belongs to the trace it was recorded in, so it is not carried into a new trace.
                ContextPropagation.PropagateTraceStateFromHeaders(activity, context.Headers);
            }

            // Baggage is always propagated, also when a transport SDK span is the parent: none of the
            // supported SDKs propagate baggage yet.
            ContextPropagation.PropagateBaggageFromHeaders(activity, context.Headers);
        }

        return activity;
    }

    public Activity? StartOutgoingPipelineActivity(string activityName, string displayName, IBehaviorContext outgoingContext)
    {
        var activity = ActivitySources.Main.CreateActivity(activityName, ActivityKind.Producer);
        if (activity == null)
        {
            return activity;
        }

        activity.SetIdFormat(ActivityIdFormat.W3C);
        activity.DisplayName = displayName;
        activity.Start();

        outgoingContext.Extensions.SetOutgoingPipelineActivity(activity);

        return activity;
    }

    public Activity? StartHandlerActivity(MessageHandler messageHandler)
    {
        if (Activity.Current == null)
        {
            // don't call StartActivity if we haven't started an activity from the incoming pipeline to avoid the handlers being sampled although the incoming message isn't.
            return null;
        }

        var activity = ActivitySources.Main.StartActivity(ActivityNames.InvokeHandlerActivityName);

        if (activity is null)
        {
            return activity;
        }

        activity.DisplayName = messageHandler.HandlerType.Name;
        activity.AddTag(ActivityTags.HandlerType, messageHandler.HandlerType.FullName);
        return activity;
    }
}