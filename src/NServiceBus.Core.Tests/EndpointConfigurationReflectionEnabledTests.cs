namespace NServiceBus.Core.Tests;

using Configuration.AdvancedExtensibility;
using MessageInterfaces;
using MessageInterfaces.MessageMapper.Reflection;
using NUnit.Framework;
using Settings;

[TestFixture]
[NonParallelizable]
public class EndpointConfigurationReflectionEnabledTests
{
    [SetUp]
    public void ResetInitializers()
    {
        Initializer.Invoked = false;
        ObsoleteInitializer.Invoked = false;
    }

    [Test]
    public void Should_default_to_reflection_emit_message_mapper_when_reflection_is_enabled()
    {
        using var _ = ReflectionEnabledSwitch.Set(true);

        var configuration = new EndpointConfiguration("Endpoint");

        Assert.That(configuration.GetSettings().Get<IMessageMapper>(), Is.InstanceOf<MessageMapper>());
    }

    [Test]
    public void Should_default_to_trimming_safe_message_mapper_when_reflection_is_disabled()
    {
        using var _ = ReflectionEnabledSwitch.Set(false);

        var configuration = new EndpointConfiguration("Endpoint");

        Assert.That(configuration.GetSettings().Get<IMessageMapper>(), Is.InstanceOf<TrimmingSafeMessageMapper>());
    }

    [Test]
    public void Should_invoke_discovered_initializers_when_reflection_is_enabled()
    {
        using var _ = ReflectionEnabledSwitch.Set(true);

        new EndpointConfiguration("Endpoint").FinalizeConfiguration([typeof(Initializer), typeof(ObsoleteInitializer)]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Initializer.Invoked, Is.True);
            Assert.That(ObsoleteInitializer.Invoked, Is.True);
        }
    }

    [Test]
    public void Should_not_invoke_discovered_initializers_when_reflection_is_disabled()
    {
        using var _ = ReflectionEnabledSwitch.Set(false);

        new EndpointConfiguration("Endpoint").FinalizeConfiguration([typeof(Initializer), typeof(ObsoleteInitializer)]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Initializer.Invoked, Is.False);
            Assert.That(ObsoleteInitializer.Invoked, Is.False);
        }
    }

    public class Initializer : INeedInitialization
    {
        public static bool Invoked { get; set; }

        public void Customize(EndpointConfiguration configuration) => Invoked = true;
    }

#pragma warning disable CS0618 // Type or member is obsolete
    public class ObsoleteInitializer : IWantToRunBeforeConfigurationIsFinalized
#pragma warning restore CS0618 // Type or member is obsolete
    {
        public static bool Invoked { get; set; }

        public void Run(SettingsHolder settings) => Invoked = true;
    }
}
