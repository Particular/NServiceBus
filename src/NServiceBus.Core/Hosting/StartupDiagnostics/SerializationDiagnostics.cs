#nullable enable

namespace NServiceBus;

using System.Collections.Generic;
using System.Text.Json.Serialization;

sealed class SerializationDiagnostics
{
    public required MainSerializerDiagnostics MainSerializer { get; init; }
    public required List<AdditionalDeserializerDiagnostics> AdditionalDeserializers { get; init; }
    public required bool AllowMessageTypeInference { get; init; }

    // Omitted when outgoing serialization is not configured, so that the section stays unchanged for those endpoints.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OutgoingSerializationDiagnostics? OutgoingSerialization { get; init; }
}

sealed class OutgoingSerializationDiagnostics
{
    public required List<OutgoingSerializerDiagnostics> Serializers { get; init; }
    public required List<OutgoingSerializerRuleDiagnostics> DestinationRules { get; init; }
    public required List<OutgoingSerializerRuleDiagnostics> MessageTypeRules { get; init; }
}

sealed class OutgoingSerializerDiagnostics
{
    public required string Type { get; init; }
    public required string ContentType { get; init; }
}

sealed class OutgoingSerializerRuleDiagnostics
{
    public required string Match { get; init; }
    public required string ContentType { get; init; }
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