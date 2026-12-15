#nullable enable

namespace NServiceBus;

using System;
using System.Diagnostics;
using System.Threading;
using Extensibility;
using Pipeline;
using Transport;

interface IActivityFactory
{
    // legacyTransportActivity: remove this parameter in v11, together with LegacyTransportParentSpan in obsoletes-v10.cs.
    Activity? StartIncomingPipelineActivity(IncomingMessage message, string receiveAddress, Activity? legacyTransportActivity);
    Activity? StartOutgoingPipelineActivity(string activityName, string displayName, IBehaviorContext outgoingContext);
    Activity? StartHandlerActivity(MessageHandler messageHandler);
    Activity? StartRecoverabilityActivity(ErrorContext context);
    void EnrichActivityWithRecoverabilityActionData(Activity activity, RecoverabilityAction recoverabilityAction, string receiveAddress);
#pragma warning disable PS0003
    void RecordError(Activity? activity, Exception exception, ContextBag contextBag, CancellationToken cancellationToken);
#pragma warning restore PS0003
}