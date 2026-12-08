#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Extensibility;
using Pipeline;
using Transport;

sealed class NoOpActivityFactory : IActivityFactory
{
    NoOpActivityFactory() { }
    public static readonly NoOpActivityFactory Instance = new();

    public Activity? StartIncomingPipelineActivity(MessageContext context, Dictionary<string, string> headers) => null;

    public Activity? StartOutgoingPipelineActivity(string activityName, string displayName, IBehaviorContext outgoingContext) => null;

    public Activity? StartHandlerActivity(MessageHandler messageHandler) => null;
    public Activity? StartRecoverabilityActivity(ErrorContext context) => null;
    public void EnrichActivityWithRecoverabilityActionData(Activity activity, RecoverabilityAction recoverabilityAction, string receiveAddress)
    {
    }

#pragma warning disable PS0003
    public void RecordError(Activity? activity, Exception exception, ContextBag contextBag, CancellationToken cancellationToken)
#pragma warning restore PS0003
    {
    }
}