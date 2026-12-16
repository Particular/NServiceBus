namespace NServiceBus.Core.Tests.TrimmedEndpoint;

using System;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

static partial class PublishWarnings
{
    public static void AssertNoWarnings(string output) =>
        Assert.That(FindWarnings(output), Is.Empty, "The publish emitted IL warnings.");

    public static string[] FindWarnings(string output) => Find(output, AnyWarning());

    public static void AssertNoCoreWarnings(string output) =>
        Assert.That(FindCoreWarnings(output), Is.Empty, "Core emitted trim or Native AOT warnings.");

    public static string[] FindCoreWarnings(string output) => Find(output, CoreWarning());

    static string[] Find(string output, Regex warning) =>
        [.. output.Split(Environment.NewLine).Where(line => warning.IsMatch(line)).Distinct()];

    [GeneratedRegex(@"warning IL\d{4}:")]
    private static partial Regex AnyWarning();

    // ILLink reports extern accessors by member name without a source location, and source packages compiled into Core by their package path.
    [GeneratedRegex(@"(?:(?:\bNServiceBus\.Core(?:[/\\]|\.dll\b)|fastexpressioncompiler\.internal\.src|particular\.licensing\.sources).*?warning IL[23]\d{3}:|warning IL[23]\d{3}: (?:NServiceBus\.|FastExpressionCompiler\.|Particular\.Licensing\.|Assembly 'NServiceBus\.Core'))", RegexOptions.IgnoreCase)]
    private static partial Regex CoreWarning();
}
