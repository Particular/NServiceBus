namespace NServiceBus.Core.Tests.Host;

using NUnit.Framework;

[TestFixture]
[NonParallelizable]
public class AppContextSwitchesTests
{
    [Test]
    public void Reflection_is_enabled_when_switch_unset()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ReflectionEnabledSwitch.WasSetBeforeTests, Is.False);
            Assert.That(ReflectionEnabledSwitch.IsEnabledBeforeTests, Is.True);
        }
    }

    [Test]
    public void Reflection_is_enabled_when_switch_is_set_to_true()
    {
        using (ReflectionEnabledSwitch.Set(true))
        {
            Assert.That(AppContextSwitches.IsReflectionEnabled, Is.True);
        }
    }

    [Test]
    public void Reflection_is_disabled_when_switch_is_set_to_false()
    {
        using (ReflectionEnabledSwitch.Set(false))
        {
            Assert.That(AppContextSwitches.IsReflectionEnabled, Is.False);
        }
    }
}
