#nullable enable

namespace NServiceBus;

using System;
using System.Diagnostics.CodeAnalysis;
using Sagas;

/// <summary>
/// A stored saga timeout returned by the timeout management APIs of a saga.
/// </summary>
/// <remarks>
/// The <see cref="Payload"/> is tracked like saga data: a change made to it while the message is handled is detected
/// and stored as a reschedule at the same due time, unless the timeout is canceled or rescheduled explicitly.
/// </remarks>
/// <typeparam name="TTimeout">The timeout message type.</typeparam>
[Experimental("NSBEXP0001")]
public sealed class SagaTimeout<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] TTimeout> : ITrackedSagaTimeout
{
    internal SagaTimeout(SagaTimeoutRecord record, TTimeout payload, ReadOnlyMemory<byte> baseline)
    {
        Record = record;
        Payload = payload;
        Baseline = baseline;
    }

    /// <summary>
    /// The timeout ID, which stays the same when the timeout is rescheduled.
    /// </summary>
    public string Id => Record.TimeoutId;

    /// <summary>
    /// The timeout message. Changes are stored when the message handling completes.
    /// </summary>
    public TTimeout Payload { get; }

    /// <summary>
    /// The last requested due time.
    /// </summary>
    public DateTimeOffset DueAt => Record.DueAt;

    internal SagaTimeoutRecord Record { get; set; }

    internal ReadOnlyMemory<byte> Baseline { get; }

    internal bool Handled { get; set; }

    SagaTimeoutRecord ITrackedSagaTimeout.Record
    {
        get => Record;
        set => Record = value;
    }

    ReadOnlyMemory<byte> ITrackedSagaTimeout.Baseline => Baseline;

    bool ITrackedSagaTimeout.Handled
    {
        get => Handled;
        set => Handled = value;
    }

    object ITrackedSagaTimeout.PayloadInstance => Payload!;
}

interface ITrackedSagaTimeout
{
    SagaTimeoutRecord Record { get; set; }
    ReadOnlyMemory<byte> Baseline { get; }
    bool Handled { get; set; }
    object PayloadInstance { get; }
}
