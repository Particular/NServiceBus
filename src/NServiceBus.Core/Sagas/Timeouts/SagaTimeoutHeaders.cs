#nullable enable

namespace NServiceBus;

static class SagaTimeoutHeaders
{
    public const string Protocol = "NServiceBus.SagaTimeouts.Protocol";
    public const string TimeoutId = "NServiceBus.SagaTimeouts.TimeoutId";
    public const string MessageId = "NServiceBus.SagaTimeouts.MessageId";
    public const string Routing = "NServiceBus.SagaTimeouts.Routing";
    public const string Control = "NServiceBus.SagaTimeouts.Control";

    public const string ProtocolName = "saga-timeouts";
    public const string ProtocolMajor = "1";
    public const string ProtocolVersion = "1.0";
    public const string ProtocolHeaderValue = ProtocolName + "/" + ProtocolVersion;

    public const string ControlQueueSuffix = ".control";
    public const string ControlContentType = "application/vnd.particular.control+json";
}
