#nullable enable

namespace NServiceBus.Core.Tests.OpenTelemetry;

using System.Diagnostics;
using Transport;

static class ActivityFactoryTestExtensions
{
    public static Activity? StartIncomingPipelineActivity(this ActivityFactory activityFactory, MessageContext context) =>
        activityFactory.StartIncomingPipelineActivity(new IncomingMessage(context.NativeMessageId, context.Headers, context.Body), context.ReceiveAddress, LegacyTransportParentSpan.Get(context.Extensions));
}
