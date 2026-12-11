#nullable enable

namespace NServiceBus;

using System.Threading;

// Counts the messages that the receive pipeline of the endpoint processed successfully, for usage reporting. The
// count does not depend on the OpenTelemetry metrics, so a change to the metrics does not change the reported usage.
sealed class UsageReportingMessageCounter
{
    long count;

    public long Count => Interlocked.Read(ref count);

    public void Increment() => Interlocked.Increment(ref count);
}
