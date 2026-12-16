namespace NServiceBus.Core.Tests.TrimmedEndpoint;

using System;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

static partial class PublishWarnings
{
    public static void AssertNoCoreWarnings(string output)
    {
        var warnings = output.Split(Environment.NewLine).Where(line => CoreWarning().IsMatch(line)).Distinct().ToArray();
        Assert.That(warnings, Is.Empty, "Core emitted trim or Native AOT warnings.");
    }

    // ILLink reports extern accessors by member name without a source location.
    [GeneratedRegex(@"(?:\bNServiceBus\.Core(?:[/\\]|\.dll\b).*?warning IL[23]\d{3}:|warning IL[23]\d{3}: (?:NServiceBus\.|Assembly 'NServiceBus\.Core'))", RegexOptions.IgnoreCase)]
    private static partial Regex CoreWarning();
}
