#nullable enable

namespace NServiceBus.Core.Tests.TrimmedEndpoint;

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

[TestFixture]
public class TrimmedEndpointTests
{
    [Test]
    [CancelAfter(600_000)]
    public async Task Scanner_disabled_endpoint_publishes_trimmed_and_processes_a_message(CancellationToken cancellationToken = default)
    {
        var artifacts = Directory.CreateTempSubdirectory("nsb-trimmed-").FullName;
        var publishOutput = Path.Combine(artifacts, "published");
        try
        {
            var publishResult = await RunProcess("dotnet",
                $"publish \"{SampleProject}\" -c Release --artifacts-path \"{artifacts}\" -p:GeneratePackageOnBuild=false -p:TreatWarningsAsErrors=false -o \"{publishOutput}\" --nologo",
                cancellationToken);

            Assert.That(publishResult.ExitCode, Is.Zero, $"Publish failed:{Environment.NewLine}{publishResult.Output}");

            Assert.That(publishResult.Output, Does.Contain("Optimizing assemblies for size"), "ILLink did not run.");
            PublishWarnings.AssertNoWarnings(publishResult.Output);

            var executable = Path.Combine(publishOutput, OperatingSystem.IsWindows() ? "TrimmedEndpoint.exe" : "TrimmedEndpoint");
            var runResult = await RunProcess(executable, "", cancellationToken);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(runResult.ExitCode, Is.Zero, $"Trimmed endpoint failed:{Environment.NewLine}{runResult.Output}");
                Assert.That(runResult.Output, Does.Contain("KEYED-DI-SUCCESS"));
                Assert.That(runResult.Output, Does.Contain("OUTBOX-REPLAY-SUCCESS"));
                Assert.That(runResult.Output, Does.Contain("TRIM-VALIDATION-SUCCESS"));
            }
        }
        finally
        {
            DeleteArtifacts(artifacts);
        }
    }

    [Test]
    // NativeAOT publish on a cold cache can take substantially longer than a trimmed publish.
    [CancelAfter(1_200_000)]
    public async Task Scanner_disabled_endpoint_publishes_and_runs_with_native_aot(CancellationToken cancellationToken = default)
    {
        var runtimeIdentifier = RuntimeIdentifierForCurrentPlatform();
        if (runtimeIdentifier is null)
        {
            Assert.Ignore("NativeAOT is not supported on this platform/architecture.");
            return;
        }

        var artifacts = Directory.CreateTempSubdirectory("nsb-aot-").FullName;
        var publishOutput = Path.Combine(artifacts, "published");
        try
        {
            var publishResult = await RunProcess("dotnet",
                $"publish \"{SampleProject}\" -c Release --artifacts-path \"{artifacts}\" -p:GeneratePackageOnBuild=false -p:RunAotValidation=true -p:TreatWarningsAsErrors=false -r {runtimeIdentifier} -o \"{publishOutput}\" --nologo",
                cancellationToken);

            Assert.That(publishResult.ExitCode, Is.Zero, $"NativeAOT publish failed:{Environment.NewLine}{publishResult.Output}");

            Assert.That(publishResult.Output, Does.Contain("Generating native code"), "Native compilation did not run.");
            PublishWarnings.AssertNoCoreWarnings(publishResult.Output);

            // The sample source must not rely on dynamic code: any IL2026/IL3050 at the sample's own call sites
            // or in the code generated into it would indicate an intercepted registration fell back to reflection
            // or keeps members annotated with RequiresUnreferencedCode.
            var sampleAotWarnings = PublishWarnings.FindConsumerWarnings(publishResult.Output, SampleDirectory, "IL2026", "IL3050");
            var generatedWarnings = PublishWarnings.FindConsumerWarnings(publishResult.Output, Path.Combine(artifacts, "obj", "TrimmedEndpoint"), "IL2026", "IL3050");
            Assert.That(generatedWarnings, Is.Empty);
            Assert.That(sampleAotWarnings, Is.Empty, "IL2026/IL3050 warnings were emitted for the sample source, including generated code. Interception of AddMessageType/AddHandler/AddSaga may have failed, or generated registrations keep members annotated with RequiresUnreferencedCode.");

            var executable = Path.Combine(publishOutput, OperatingSystem.IsWindows() ? "TrimmedEndpoint.exe" : "TrimmedEndpoint");
            var runResult = await RunProcess(executable, "", cancellationToken);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(runResult.ExitCode, Is.Zero, $"NativeAOT endpoint failed:{Environment.NewLine}{runResult.Output}");
                Assert.That(runResult.Output, Does.Contain("KEYED-DI-SUCCESS"));
                Assert.That(runResult.Output, Does.Contain("OUTBOX-REPLAY-SUCCESS"));
                Assert.That(runResult.Output, Does.Contain("TRIM-VALIDATION-SUCCESS"));
            }
        }
        finally
        {
            DeleteArtifacts(artifacts);
        }
    }

    static void DeleteArtifacts(string artifacts)
    {
        try
        {
            Directory.Delete(artifacts, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TestContext.Progress.WriteLine($"Failed to delete publish artifacts in {artifacts}: {ex.Message}");
        }
    }

    static readonly string SampleDirectory = Path.GetFullPath(Path.Combine(
        TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "TrimmedEndpoint"));

    static readonly string SampleProject = Path.Combine(SampleDirectory, "TrimmedEndpoint.csproj");

    static string? RuntimeIdentifierForCurrentPlatform()
    {
        var architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.X86 => null,
            Architecture.Arm => null,
            Architecture.Arm64 => "arm64",
            Architecture.Wasm => null,
            Architecture.S390x => null,
            Architecture.LoongArch64 => null,
            Architecture.Armv6 => null,
            Architecture.Ppc64le => null,
            Architecture.RiscV64 => null,
            _ => null
        };

        if (architecture is null)
        {
            return null;
        }

        if (OperatingSystem.IsWindows())
        {
            return $"win-{architecture}";
        }

        if (OperatingSystem.IsLinux())
        {
            return $"linux-{architecture}";
        }

        if (OperatingSystem.IsMacOS())
        {
            return $"osx-{architecture}";
        }

        return null;
    }

    static async Task<ProcessResult> RunProcess(string fileName, string arguments, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        // The warning checks parse the English diagnostic text.
        startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
        // Build servers started by the publish inherit the redirected pipes and would block reading them to the end.
        startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        startInfo.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        startInfo.Environment["UseSharedCompilation"] = "false";

        using var process = Process.Start(startInfo)!;

        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken);

        return new ProcessResult(process.ExitCode, (await outputTask) + Environment.NewLine + (await errorTask));
    }

    sealed record ProcessResult(int ExitCode, string Output);
}
