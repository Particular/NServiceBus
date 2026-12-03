#nullable enable

namespace NServiceBus;

using System.Diagnostics;
using Pipeline;
using Transport;

sealed class NoOpActivityFactory : IActivityFactory
{
    NoOpActivityFactory() { }
    public static readonly NoOpActivityFactory Instance = new();

    public Activity? StartIncomingPipelineActivity(MessageContext context) => null;

    public Activity? StartOutgoingPipelineActivity(string activityName, string displayName, IBehaviorContext outgoingContext) => null;

    public Activity? StartHandlerActivity(MessageHandler messageHandler) => null;
    public Activity? StartRecoverabilityActivity(ErrorContext context) => null;
    public void EnrichActivityWithRecoverabilityActionData(Activity activity, RecoverabilityAction recoverabilityAction, string receiveAddress)
    {
    }
}