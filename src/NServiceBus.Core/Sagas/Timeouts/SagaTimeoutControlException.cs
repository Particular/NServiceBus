#nullable enable

namespace NServiceBus;

using System;

/// <summary>
/// A control message that can never be processed, for example because it arrived on the wrong queue or has an unreadable body. It is moved to the error queue without retries.
/// </summary>
sealed class SagaTimeoutControlException : Exception
{
    public SagaTimeoutControlException(string message) : base(message)
    {
    }

    public SagaTimeoutControlException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
