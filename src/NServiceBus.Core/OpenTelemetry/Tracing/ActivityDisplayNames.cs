#nullable enable

namespace NServiceBus;

static class ActivityDisplayNames
{
    public const string ProcessMessage = "process message";
    public const string PublishEvent = "publish event";
    public const string SubscribeEvent = "subscribe event";
    public const string UnsubscribeEvent = "unsubscribe event";
    public const string SendMessage = "send message";
    public const string ReplyMessage = "reply";
    public const string Recoverability = "recover";
    public const string MoveToError = "move to error";

    internal const string ImmediateRetryOperation = "immediate retry";
    internal const string DelayedRetryOperation = "delayed retry";
    internal const string DiscardOperation = "discard";
}