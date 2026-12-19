#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Hosting.Helpers;
using Settings;
using Support;

class AssemblyScanningComponent
{
    public static AssemblyScanningComponent Initialize(Configuration configuration, SettingsHolder settings)
    {
        if (configuration.AssemblyScannerConfiguration.Disable)
        {
            return new AssemblyScanningComponent([]);
        }

        if (!RuntimeEnvironment.IsReflectionEnabled)
        {
            throw new Exception("Assembly scanning requires NServiceBus's reflection-based features, which are disabled by default when an application is published with trimming or Native AOT. Disable assembly scanning with 'endpointConfiguration.AssemblyScanner().Disable = true' and register handlers, sagas, and message types with 'AddHandler<THandler>()', 'AddSaga<TSaga>()', and 'AddMessageType<TMessage>()' in code that the NServiceBus source generator intercepts. Alternatively, in a trimmed application that supports dynamic code, set the 'NServiceBusReflectionEnabled' MSBuild property to 'true' to enable assembly scanning. The publish then reports trim warnings, and the assemblies that contain handlers, sagas, and message types must be rooted, for example with a 'TrimmerRootAssembly' item, so that trimming keeps them. Native AOT applications cannot use assembly scanning.");
        }

        if (!configuration.DynamicCodeSupported)
        {
            throw new Exception("Assembly scanning requires to access unreferenced and dynamic code which is not supported on this system. Please disable assembly scanning and add manual registrations for handler, sagas, etc. using the corresponding APIs");
        }

        if (configuration.UserProvidedTypes != null)
        {
            return new AssemblyScanningComponent(configuration.UserProvidedTypes);
        }

        var assemblyScannerSettings = configuration.AssemblyScannerConfiguration;

        if (!assemblyScannerSettings.ScanAppDomainAssemblies && !assemblyScannerSettings.ScanFileSystemAssemblies)
        {
            throw new Exception($"Both file and appdomain scanning has been turned off which results in no assemblies being scanned. Enable `{nameof(AssemblyScannerConfiguration.ScanAppDomainAssemblies)}` or `{nameof(AssemblyScannerConfiguration.ScanFileSystemAssemblies)}` to scan assemblies, or set `{nameof(AssemblyScannerConfiguration.Disable)}` to 'true' to explicitly disable assembly scanning.");
        }

        var scannableAssemblies = ScanAssemblies(assemblyScannerSettings);
        var availableTypes = scannableAssemblies.Types.ToList();

        // Deliberately strongly typed because we need to truncate this super large section when writing to the logs
        var assemblyScanningDiagnostics = new AssemblyScanningDiagnostics(
            scannableAssemblies.Assemblies.Select(a => new AssemblyDetails(a.FullName ?? "Unknown assembly", FileVersionRetriever.GetFileVersion(a))),
            scannableAssemblies.SkippedFiles.Select(f => new SkippedFile(f.FilePath, f.SkipReason)),
            scannableAssemblies.ErrorsThrownDuringScanning,
            assemblyScannerSettings
        );

        settings.AddStartupDiagnosticsSection(AssemblyScanningDiagnostics.SectionName, assemblyScanningDiagnostics, StartupDiagnosticsJsonContext.Default.AssemblyScanningDiagnostics);

        return new AssemblyScanningComponent(availableTypes);
    }

    [RequiresUnreferencedCode("Assembly scanning cannot dynamically load the correct assemblies and types when trimming is enabled.")]
    static AssemblyScannerResults ScanAssemblies(AssemblyScannerConfiguration assemblyScannerSettings)
    {
        var directoryToScan = AppDomain.CurrentDomain.RelativeSearchPath ?? AppDomain.CurrentDomain.BaseDirectory;

        var assemblyScanner = new AssemblyScanner(directoryToScan)
        {
            AssembliesToSkip = assemblyScannerSettings.ExcludedAssemblies,
            TypesToSkip = assemblyScannerSettings.ExcludedTypes,
            ScanNestedDirectories = assemblyScannerSettings.ScanAssembliesInNestedDirectories,
            ThrowExceptions = assemblyScannerSettings.ThrowExceptions,
            ScanFileSystemAssemblies = assemblyScannerSettings.ScanFileSystemAssemblies,
            ScanAppDomainAssemblies = assemblyScannerSettings.ScanAppDomainAssemblies,
            AdditionalAssemblyScanningPath = assemblyScannerSettings.AdditionalAssemblyScanningPath
        };

        return assemblyScanner.GetScannableAssemblies();
    }

    AssemblyScanningComponent(IList<Type> availableTypes) => AvailableTypes = availableTypes;

    public IList<Type> AvailableTypes { get; }

    public class Configuration(SettingsHolder settings)
    {
        // Testability hook until a dedicated AOT test project exists.
        public bool DynamicCodeSupported { get; set; } = System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;

        public List<Type>? UserProvidedTypes { get; set; }

        public AssemblyScannerConfiguration AssemblyScannerConfiguration => settings.GetOrCreate<AssemblyScannerConfiguration>();

        public IList<Type> AvailableTypes => settings.Get<IList<Type>>(TypesToScanSettingsKey);

        public void SetDefaultAvailableTypes(IList<Type> scannedTypes) => settings.SetDefault(TypesToScanSettingsKey, scannedTypes);

        static readonly string TypesToScanSettingsKey = "TypesToScan";
    }
}