#nullable enable

namespace NServiceBus;

// Stored in the ContextBag of the outgoing physical message context, with the message ID, so that only the message it was made for is wrapped.
sealed record EnvelopeWrapDecision(string MessageId, string Format)
{
    public const string ContextBagKey = "NServiceBus.EnvelopeWrapDecision";
}