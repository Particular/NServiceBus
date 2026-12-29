#nullable enable

namespace NServiceBus;

using Sagas;

enum SagaTimeoutChangeKind
{
    Requested,
    Rescheduled,
    Canceled,
    Triggered,
    Rejected
}

/// <summary>
/// A change to the timeouts of a saga, recorded while a message is handled and reported when the message completes.
/// </summary>
sealed record SagaTimeoutChange(SagaTimeoutChangeKind Kind, string TimeoutId, SagaTimeoutRecord? Record = null, string? RejectedReason = null, string? RequestedChange = null);
