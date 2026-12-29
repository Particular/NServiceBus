namespace NServiceBus.Core.Tests.TrimmedEndpoint;

using System;
using System.Linq;
using NUnit.Framework;

[TestFixture]
public class PublishWarningsTests
{
    [Test]
    public void Should_find_every_IL_warning()
    {
        var output = string.Join(Environment.NewLine,
            "/src/NServiceBus.Core/AppContextSwitches.cs(57,5): warning IL4000: Return value of method or property 'NServiceBus.AppContextSwitches.IsReflectionEnabled.get' is not a constant value.",
            "/src/NServiceBus.Core/EndpointCreator.cs(10,9): Trim analysis warning IL2026: NServiceBus.EndpointCreator.Configure(): Using member 'X' which has 'RequiresUnreferencedCodeAttribute'.",
            "/src/Sample/Program.cs(3,1): AOT analysis warning IL3050: Program.Main(): Using member 'Y' which has 'RequiresDynamicCodeAttribute'.",
            "/src/Sample/Program.cs(4,1): warning CS0618: 'Endpoint' is obsolete.",
            "Build succeeded.");

        Assert.That(PublishWarnings.FindWarnings(output), Has.Length.EqualTo(3)
            .And.Some.Contains("warning IL4000:")
            .And.Some.Contains("warning IL2026:")
            .And.Some.Contains("warning IL3050:"));
    }

    [Test]
    public void Should_attribute_core_and_source_package_warnings_without_matching_unrelated_callers()
    {
        var core = new[]
        {
            "/repo/src/NServiceBus.Core/Foo.cs(1,2): warning IL2110: Method 'X' has a problem.",
            @"C:\repo\src\NServiceBus.Core\Foo.cs(1,2): warning IL2057: Method 'X' has a problem.",
            "/home/user/.nuget/packages/fastexpressioncompiler.internal.src/1.0/src/Foo.cs(1,2): warning IL2026: X",
            @"C:\users\u\.nuget\packages\particular.licensing.sources\1.0\Foo.cs(1,2): warning IL3050: X",
            "ILLink : Trim analysis warning IL2110: NServiceBus.KeyedServiceCollectionAdapter.UnsafeAccessor.GetImplementationType(ServiceDescriptor): Field 'Microsoft.Extensions.DependencyInjection.ServiceDescriptor._implementationType' is accessed via reflection.",
            "ILC : Trim analysis warning IL2057: NServiceBus.TransportReceiveToPhysicalMessageConnector.DeserializeRoutingStrategy(Dictionary`2<String,String>): Unrecognized value passed to 'System.Type.GetType(String,Boolean)'.",
            "NServiceBus.Foo.Bar(): Trim analysis warning IL2057: X",
            "warning IL2057: Method 'NServiceBus.Foo.Bar()' has a problem.",
            "warning IL2026: Assembly 'NServiceBus.Core' produced trim warnings."
        };
        var unrelated = new[]
        {
            "/src/Other/Program.cs(1,2): warning IL2026: Other.Main(): Calls NServiceBus.Foo.Bar().",
            "warning IL2057: Other.Foo(): Calls NServiceBus.Foo.Bar().",
            "/src/NServiceBus.Core/Foo.cs(1,2): warning IL4000: X",
            "/src/NServiceBus.CoreExtra/Foo.cs(1,2): warning IL2026: X"
        };
        Assert.That(PublishWarnings.FindCoreWarnings(string.Join("\n", core.Concat(unrelated))), Is.EquivalentTo(core));
    }

    [TestCase("/var/tmp/Sample", "/private/var/tmp/Sample/Generated.g.cs(1,1): warning IL2026: X", "/var/tmp/Other/Generated.g.cs(1,1): warning IL2026: X")]
    [TestCase("/src/Sample", "/src/Sample/obj/Release/generated/Generator.g.cs(2,4): warning IL2026: X", "/src/SampleOther/Program.cs(1,1): warning IL2026: X")]
    [TestCase(@"C:\src\Sample", @"C:\src\Sample\obj\generated\Generator.g.cs(2,4): warning IL3050: X", @"C:\src\SampleOther\Program.cs(1,1): warning IL3050: X")]
    public void Should_find_consumer_warnings_including_generated_files(string directory, string expected, string unrelated)
    {
        var output = string.Join("\r\n", expected, expected, unrelated,
            "/src/Other/Program.cs(1,1): warning IL2026: X",
            "warning IL2026: NServiceBus.Foo(): X",
            directory + "/Program.cs(1,1): warning IL4000: X");
        Assert.That(PublishWarnings.FindConsumerWarnings(output, directory, "IL2026", "IL3050"), Is.EqualTo(new[] { expected }));
    }
}
