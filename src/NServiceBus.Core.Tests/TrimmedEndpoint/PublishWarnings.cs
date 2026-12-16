namespace NServiceBus.Core.Tests.TrimmedEndpoint;

using System;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

static partial class PublishWarnings
{
    public static void AssertNoWarnings(string output) =>
        Assert.That(Find(output, AnyWarning()), Is.Empty, "The publish emitted trim or Native AOT warnings.");

    public static void AssertNoCoreWarnings(string output) =>
        Assert.That(Find(output, CoreWarning()), Is.Empty, "Core emitted trim or Native AOT warnings.");

    static string[] Find(string output, Regex warning) =>
        [.. output.Split(Environment.NewLine).Where(line => warning.IsMatch(line)).Distinct()];

    [GeneratedRegex(@"warning IL[23]\d{3}:")]
    private static partial Regex AnyWarning();

    // ILLink reports extern accessors by member name without a source location, and source packages compiled into Core by their package path.
    [GeneratedRegex(@"(?:(?:\bNServiceBus\.Core(?:[/\\]|\.dll\b)|fastexpressioncompiler\.internal\.src|particular\.licensing\.sources).*?warning IL[23]\d{3}:|warning IL[23]\d{3}: (?:NServiceBus\.|FastExpressionCompiler\.|Particular\.Licensing\.|Assembly 'NServiceBus\.Core'))", RegexOptions.IgnoreCase)]
    private static partial Regex CoreWarning();
}
