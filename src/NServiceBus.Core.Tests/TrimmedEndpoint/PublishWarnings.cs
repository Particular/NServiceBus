namespace NServiceBus.Core.Tests.TrimmedEndpoint;

using System;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

static partial class PublishWarnings
{
    public static void AssertNoWarnings(string output) =>
        Assert.That(FindWarnings(output), Is.Empty, "The publish emitted IL warnings.");

    public static string[] FindWarnings(string output) => Find(output, WarningCode());

    public static void AssertNoCoreWarnings(string output) =>
        Assert.That(FindCoreWarnings(output), Is.Empty, "Core emitted trim or Native AOT warnings.");

    public static string[] FindCoreWarnings(string output) => Find(output, CoreWarning());

    public static string[] FindConsumerWarnings(string output, string projectDirectory, params string[] warningCodes)
    {
        var comparison = projectDirectory.Contains('\\')
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var directory = NormalizePath(projectDirectory).TrimEnd('/') + "/";
        return [.. Lines(output).Where(line =>
        {
            var file = WarningFilePath().Match(line);
            var warning = WarningCode().Match(line);
            return file.Success && warning.Success && warningCodes.Contains(warning.Groups["code"].Value, StringComparer.OrdinalIgnoreCase)
                && NormalizePath(file.Groups["path"].Value).StartsWith(directory, comparison);
        }).Distinct()];
    }

    static string[] Find(string output, Regex warning) => [.. Lines(output).Where(line => warning.IsMatch(line)).Distinct()];

    static string[] Lines(string output) => output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    // On macOS the compiler can resolve the /var symlink in a temporary project path.
    static string NormalizePath(string path) =>
        path.StartsWith("/private/var/", StringComparison.Ordinal) ? path["/private".Length..] : path.Replace('\\', '/');

    [GeneratedRegex(@"warning (?<code>IL\d{4}):", RegexOptions.IgnoreCase)]
    private static partial Regex WarningCode();

    [GeneratedRegex(@"^\s*(?<path>.+?)\(\d+(,\d+)*\): ")]
    private static partial Regex WarningFilePath();

    // ILLink can report a Core member without a source location or attribute it to a source package.
    [GeneratedRegex("""
        (?:
            (?:\bNServiceBus\.Core(?:[/\\]|\.dll\b)|fastexpressioncompiler\.internal\.src|particular\.licensing\.sources)
            .*? warning\s IL[23]\d{3}:
          | ^\s* (?:NServiceBus\.|FastExpressionCompiler\.|Particular\.Licensing\.) .*? :\s*
            (?:(?:Trim|AOT)\s analysis\s)? warning\s IL[23]\d{3}:
          | warning\s IL[23]\d{3}: \s* (?:(?:Method|Field|Type)\s+'?)?
            (?:NServiceBus\.|FastExpressionCompiler\.|Particular\.Licensing\.|Assembly\s 'NServiceBus\.Core')
        )
        """, RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex CoreWarning();
}
