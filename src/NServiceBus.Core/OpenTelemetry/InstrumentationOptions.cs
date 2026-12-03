#nullable enable

namespace NServiceBus;

/// <summary>
/// Controls opt-in OpenTelemetry instrumentation behaviors.
/// Accessed via <c>endpointConfiguration.Tracing()</c>.
/// </summary>
public partial class InstrumentationOptions
{
    /// <summary>
    /// Initializes the options with their defaults.
    /// </summary>
    public InstrumentationOptions() => ApplyPreV11Defaults();

    // Implemented in obsoletes-v10.cs. A partial void method without an implementation is removed
    // by the compiler, so deleting that file makes the initializers below the final defaults.
    partial void ApplyPreV11Defaults();
}
