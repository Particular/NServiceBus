using System;
using NServiceBus;
using NServiceBus.Core.Tests;
using NServiceBus.Support;
using NUnit.Framework;

#pragma warning disable CA1050 // Outside any namespace so NUnit runs it before every fixture in the assembly.
[SetUpFixture]
public class ReflectionEnabledDefaultCapture
#pragma warning restore CA1050
{
    [OneTimeSetUp]
    public void Capture()
    {
        ReflectionEnabledSwitch.WasSetBeforeTests = AppContext.TryGetSwitch(RuntimeEnvironment.ReflectionEnabledSwitchName, out _);
        ReflectionEnabledSwitch.IsEnabledBeforeTests = RuntimeEnvironment.IsReflectionEnabled;
    }
}
