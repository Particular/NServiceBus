namespace NServiceBus.Core.Tests;

using System;
using Support;

// Tests that use this helper must be [NonParallelizable] because the switch is process-wide.
static class ReflectionEnabledSwitch
{
    public static IDisposable Set(bool isEnabled)
    {
        AppContext.SetSwitch(RuntimeEnvironment.ReflectionEnabledSwitchName, isEnabled);
        return new Restore();
    }

    // AppContext cannot unset a switch, so the default is captured before any test sets it.
    public static bool WasSetBeforeTests { get; set; }

    public static bool IsEnabledBeforeTests { get; set; }

    sealed class Restore : IDisposable
    {
        public void Dispose() => AppContext.SetSwitch(RuntimeEnvironment.ReflectionEnabledSwitchName, true);
    }
}
