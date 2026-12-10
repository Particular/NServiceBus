#nullable enable

namespace NServiceBus;

using System.Collections.Generic;
using System.Text.Json.Serialization;

sealed class SerializationDiagnostics
{
    public required MainSerializerDiagnostics MainSerializer { get; init; }
    public required List<AdditionalDeserializerDiagnostics> AdditionalDeserializers { get; init; }
    public required bool AllowMessageTypeInference { get; init; }

    // Omitted when no outgoing serializer is configured, so that the section stays unchanged for those endpoints.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OutgoingSerializerDiagnostics>? OutgoingSerializers { get; init; }
}

sealed class OutgoingSerializerDiagnostics
{
    public required string Type { get; init; }
    public required string ContentType { get; init; }
    public required List<string> Destinations { get; init; }
    public required List<string> MessageTypes { get; init; }
}

sealed class MainSerializerDiagnostics
{
    public required string Type { get; init; }
    public required string Version { get; init; }
    public required string ContentType { get; init; }
    public required bool SupportsZeroLengthMessages { get; init; }
}

sealed class AdditionalDeserializerDiagnostics
{
    public required string Type { get; init; }
    public required string Version { get; init; }
    public required string ContentType { get; init; }
    public required bool SupportsZeroLengthMessages { get; init; }
}