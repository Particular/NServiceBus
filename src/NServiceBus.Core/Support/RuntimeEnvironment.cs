#nullable enable

namespace NServiceBus.Support;

using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

/// <summary>
/// Abstracts the runtime environment.
/// </summary>
public static class RuntimeEnvironment
{
    static RuntimeEnvironment()
    {
        MachineName = Environment.MachineName;
    }

    /// <summary>
    /// Returns the machine name where this endpoint is currently running.
    /// </summary>
    public static string MachineName { get; private set; }


    internal static void SetMachineName(string machineName)
    {
        MachineName = machineName;
    }

    /// <summary>
    /// The name of the runtime feature switch that controls the reflection-based features of NServiceBus.
    /// </summary>
    /// <remarks>
    /// The switch is enabled when it is not set. For executables published with trimming or Native AOT, the NServiceBus build targets
    /// set it to <c>false</c> unless the project sets the <c>NServiceBusReflectionEnabled</c> MSBuild property.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public const string ReflectionEnabledSwitchName = "NServiceBus.IsReflectionEnabled";

    /// <summary>
    /// Gets a value that indicates whether the reflection-based features of NServiceBus are enabled.
    /// </summary>
    /// <remarks>
    /// <para>
    /// When <c>false</c>, NServiceBus does not scan assemblies, load types by name, infer message hierarchies at runtime, or use the <c>Reflection.Emit</c> message mapper or FastExpressionCompiler.
    /// Handlers, sagas, and message types must be explicitly registered in code.
    /// </para>
    /// <para>
    /// The AOT publish process treats the switch as a constant and removes the guarded code when it is <c>false</c>.
    /// To guard code, check this property alone in an <c>if</c> statement, or in an early <c>throw</c> or <c>return</c>, and nest any other conditions inside it.
    /// The linker can not reliably confirm branching statements with multiple conditions such as <c>if (RuntimeEnvironment.IsReflectionEnabled &amp;&amp; SomeOtherCondition)</c>.
    /// </para>
    /// <para>
    /// This check is also used by other NServiceBus components to properly guard against features that do not work with assembly trimming or ahead-of-time compilation.
    /// </para>
    /// </remarks>
    // See docs/trimming-and-aot.md#reflection-based-features for what the switch gates.
    [EditorBrowsable(EditorBrowsableState.Never)]
    [FeatureSwitchDefinition(ReflectionEnabledSwitchName)]
    [FeatureGuard(typeof(RequiresUnreferencedCodeAttribute))]
#pragma warning disable IL4000 // NServiceBus.targets turns the switch off for trimmed and Native AOT publishing.
    public static bool IsReflectionEnabled =>
        !AppContext.TryGetSwitch(ReflectionEnabledSwitchName, out var isEnabled) || isEnabled;
#pragma warning restore IL4000
}