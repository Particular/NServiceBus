namespace NServiceBus.Core.Tests.TrimmedEndpoint;

using System;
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
}
