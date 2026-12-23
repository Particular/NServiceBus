namespace NServiceBus.Core.Tests.TrimmedEndpoint;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Support;

[TestFixture]
public partial class PackageConsumerTests
{
    [OneTimeSetUp]
    public async Task PackCore()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));

        root = Path.Combine(Path.GetTempPath(), "nservicebus-package-tests", Guid.NewGuid().ToString("N"));
        feed = Path.Combine(root, "feed");

        var coreProject = Path.GetFullPath(Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..", "..", "..", "..",
            "NServiceBus.Core",
            "NServiceBus.Core.csproj"));

        var packResult = await RunProcess("dotnet", $"pack \"{coreProject}\" -c Release -o \"{feed}\" --nologo", timeout.Token);
        Assert.That(packResult.ExitCode, Is.Zero, $"Pack failed:{Environment.NewLine}{packResult.Output}");

        var nupkg = Directory.GetFiles(feed, "NServiceBus.*.nupkg").SingleOrDefault();
        Assert.That(nupkg, Is.Not.Null, "No NServiceBus package was produced by the pack.");

        untrimmedCoreAssembly = Path.Combine(root, "untrimmed", "NServiceBus.Core.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(untrimmedCoreAssembly)!);

        using (var archive = ZipFile.OpenRead(nupkg!))
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(archive.GetEntry("build/net10.0/NServiceBus.targets"), Is.Not.Null);
                Assert.That(archive.GetEntry("buildTransitive/net10.0/NServiceBus.targets"), Is.Not.Null);
            }

            var coreAssemblyEntry = archive.GetEntry("lib/net10.0/NServiceBus.Core.dll");
            Assert.That(coreAssemblyEntry, Is.Not.Null, "The package does not contain NServiceBus.Core.dll.");
            coreAssemblyEntry!.ExtractToFile(untrimmedCoreAssembly);
        }

        packageVersion = Path.GetFileNameWithoutExtension(nupkg)!["NServiceBus.".Length..];

        // The removal checks below are only meaningful when the members exist before trimming.
        var untrimmedMembers = ReadTypesAndMethods(untrimmedCoreAssembly);
        Assert.That(ReflectionBasedMembers.Where(member => !untrimmedMembers.Contains(member)), Is.Empty, "The untrimmed NServiceBus.Core.dll does not contain the members the trimming checks look for.");
    }

    [OneTimeTearDown]
    public void DeleteRoot()
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (Exception ex)
        {
            TestContext.Progress.WriteLine($"Failed to clean up test directory {root}: {ex.Message}");
        }
    }

    [Test]
    [CancelAfter(1_800_000)]
    public async Task Packaged_consumer_gets_interceptors_and_disables_reflection_without_explicit_props(CancellationToken cancellationToken = default)
    {
        // Interceptor support and the feature switch must come from the packed NServiceBus.props and
        // NServiceBus.targets, not from explicit project settings.
        var publish = await PublishConsumer("default", "", cancellationToken);

        PublishWarnings.AssertNoCoreWarnings(publish.Output);
        AssertNoConsumerTrimWarnings(publish.Output, publish.ProjectDirectory);

        Assert.That(await ReadReflectionEnabledSwitch(publish.Directory, cancellationToken), Is.False, "NServiceBus.targets must disable reflection for a trimmed executable.");

        var trimmedMembers = ReadTypesAndMethods(Path.Combine(publish.Directory, "NServiceBus.Core.dll"));
        Assert.That(ReflectionBasedMembers.Where(trimmedMembers.Contains), Is.Empty, "ILLink kept reflection-based members although the feature switch is off.");

        var executable = Path.Combine(publish.Directory, OperatingSystem.IsWindows() ? "PackageConsumer.exe" : "PackageConsumer");
        var runResult = await RunProcess(executable, "", cancellationToken);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(runResult.ExitCode, Is.Zero, $"Packaged consumer failed:{Environment.NewLine}{runResult.Output}");
            Assert.That(runResult.Output, Does.Contain("TRIM-VALIDATION-SUCCESS"));
        }
    }

    [Test]
    [CancelAfter(1_800_000)]
    public async Task Packaged_consumer_keeps_reflection_based_features_when_opted_in(CancellationToken cancellationToken = default)
    {
        var publish = await PublishConsumer("reflection-enabled", "-p:NServiceBusReflectionEnabled=true", cancellationToken);

        AssertNoConsumerTrimWarnings(publish.Output, publish.ProjectDirectory);
        Assert.That(FindCoreTrimWarnings(publish.Output), Is.EquivalentTo(ExpectedOptInCoreWarnings), "The opt-in publish must report IL2026 for exactly the Core call sites that the NServiceBus.IsReflectionEnabled switch guards.");

        Assert.That(await ReadReflectionEnabledSwitch(publish.Directory, cancellationToken), Is.True, "An explicit NServiceBusReflectionEnabled value must win over the trimmed default.");

        var linkedMembers = ReadTypesAndMethods(Path.Combine(publish.Directory, "NServiceBus.Core.dll"));
        Assert.That(ReflectionBasedMembers.Where(member => !linkedMembers.Contains(member)), Is.Empty, "ILLink removed reflection-based members although the feature switch is on.");
    }

    // Each mode gets its own project directory because ILLink reuses its output from a shared obj directory when only the switch value changes.
    async Task<PublishedConsumer> PublishConsumer(string mode, string additionalArguments, CancellationToken cancellationToken)
    {
        var consumer = Path.Combine(root, $"consumer-{mode}");
        var publishOutput = Path.Combine(root, $"publish-{mode}");
        // A dedicated packages folder keeps the restore isolated from any stale global-cache extraction of the
        // same package version, so the freshly packed NServiceBus.targets is always the one that is imported.
        var packagesDir = Path.Combine(root, $"packages-{mode}");

        Directory.CreateDirectory(consumer);
        await File.WriteAllTextAsync(Path.Combine(consumer, "nuget.config"), $$"""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <clear />
                <add key="local" value="{{feed}}" />
                <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
            </configuration>
            """, cancellationToken);

        // The consumer references the PACKAGE (no project reference, no explicit CompilerVisibleProperty /
        // InterceptorsNamespaces): everything must flow from the packed buildTransitive NServiceBus.props.
        await File.WriteAllTextAsync(Path.Combine(consumer, "PackageConsumer.csproj"), $$"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <LangVersion>preview</LangVersion>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
                <TrimmerSingleWarn>false</TrimmerSingleWarn>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="NServiceBus" Version="{{packageVersion}}" />
              </ItemGroup>
            </Project>
            """, cancellationToken);

        // NuGet imports NServiceBus.targets before the consumer's Directory.Build.targets.
        await File.WriteAllTextAsync(Path.Combine(consumer, "Directory.Build.targets"), """
            <Project>
              <PropertyGroup>
                <PublishTrimmed>true</PublishTrimmed>
              </PropertyGroup>
            </Project>
            """, cancellationToken);

        await File.WriteAllTextAsync(Path.Combine(consumer, "Program.cs"), ConsumerProgram, cancellationToken);

        var consumerProject = Path.Combine(consumer, "PackageConsumer.csproj");
        var publishResult = await RunProcess("dotnet",
            $"publish \"{consumerProject}\" -c Release --self-contained true -p:TreatWarningsAsErrors=false {additionalArguments} -p:RestorePackagesPath=\"{packagesDir}\" -o \"{publishOutput}\" --nologo",
            cancellationToken);

        Assert.That(publishResult.ExitCode, Is.Zero, $"Consumer publish failed:{Environment.NewLine}{publishResult.Output}");

        return new PublishedConsumer(publishOutput, consumer, publishResult.Output);
    }

    // The AddMessageType/AddHandler/AddSaga calls must be intercepted; otherwise the RequiresUnreferencedCode
    // fallback surfaces as IL2026 at the consumer's own call sites.
    static void AssertNoConsumerTrimWarnings(string output, string projectDirectory)
    {
        var consumerTrimWarnings = PublishWarnings.FindConsumerWarnings(output, projectDirectory, "IL2026");
        Assert.That(consumerTrimWarnings, Is.Empty, "Packaged interceptor support did not suppress IL2026 for the consumer source.");
    }

    static string[] FindCoreTrimWarnings(string output) =>
        [.. PublishWarnings.FindCoreWarnings(output)
            .Select(line => CoreTrimWarning().Match(line) is { Success: true } match
                ? $"{match.Groups["code"].Value} {match.Groups["caller"].Value} -> {match.Groups["callee"].Value}"
                : line)
            .Distinct()];

    static async Task<bool> ReadReflectionEnabledSwitch(string publishDirectory, CancellationToken cancellationToken)
    {
        var runtimeConfigPath = Path.Combine(publishDirectory, "PackageConsumer.runtimeconfig.json");
        Assert.That(File.Exists(runtimeConfigPath), Is.True, "Published consumer has no runtimeconfig.json.");
        using var runtimeConfig = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(runtimeConfigPath, cancellationToken));
        var configProperties = runtimeConfig.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties");
        Assert.That(configProperties.TryGetProperty(RuntimeEnvironment.ReflectionEnabledSwitchName, out var switchValue), Is.True, "NServiceBus.IsReflectionEnabled switch missing from runtimeconfig.json.");
        return switchValue.GetBoolean();
    }

    static HashSet<string> ReadTypesAndMethods(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var peReader = new PEReader(stream);
        var reader = peReader.GetMetadataReader();

        var members = new HashSet<string>(StringComparer.Ordinal);
        foreach (var typeHandle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(typeHandle);
            var typeName = GetFullName(reader, type);
            members.Add(typeName);

            foreach (var methodHandle in type.GetMethods())
            {
                members.Add($"{typeName}::{reader.GetString(reader.GetMethodDefinition(methodHandle).Name)}");
            }
        }

        return members;

        static string GetFullName(MetadataReader reader, TypeDefinition type)
        {
            var name = reader.GetString(type.Name);
            var declaringType = type.GetDeclaringType();
            if (!declaringType.IsNil)
            {
                return $"{GetFullName(reader, reader.GetTypeDefinition(declaringType))}+{name}";
            }

            var typeNamespace = reader.GetString(type.Namespace);
            return typeNamespace.Length == 0 ? name : $"{typeNamespace}.{name}";
        }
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

    [GeneratedRegex(@"warning (?<code>IL\d{4}): (?<caller>[^(]+)\([^)]*\): Using member '(?<callee>[^'(]+)\(")]
    private static partial Regex CoreTrimWarning();

    string root;
    string feed;
    string packageVersion;
    string untrimmedCoreAssembly;

    // The members that the NServiceBus.IsReflectionEnabled switch guards and that the consumer below reaches.
    static readonly string[] ReflectionBasedMembers =
    [
        "NServiceBus.Hosting.Helpers.AssemblyScanner",
        "NServiceBus.AssemblyScanningComponent::ScanAssemblies",
        "NServiceBus.Unicast.MessageHandlerRegistry::AddScannedHandlers",
        "NServiceBus.SagaComponent+Settings::AddDiscoveredSagas",
        "NServiceBus.InstallerComponent+Settings::AddScannedInstallers",
        "NServiceBus.Features.FeatureComponent+Settings::AddScannedTypes",
        "NServiceBus.EndpointConfiguration::InvokeDiscoveredInitializers",
        "NServiceBus.MessageInterfaces.MessageMapper.Reflection.MessageMapper",
        "NServiceBus.Unicast.Messages.MessageMetadataRegistry::GetType",
        "NServiceBus.Unicast.Messages.MessageMetadataRegistry::CreateMetadataWithRuntimeHierarchy",
        "NServiceBus.Unicast.Messages.MessageMetadataRegistry::GetRuntimeMessageHierarchy",
        "NServiceBus.TransportReceiveToPhysicalMessageConnector::LoadEventType",
        "NServiceBus.SagaPersistenceBehavior::LoadSagaType",
        "FastExpressionCompiler.ExpressionCompiler::CompileFast"
    ];

    static readonly string[] ExpectedOptInCoreWarnings =
    [
        "IL2026 NServiceBus.AssemblyScanningComponent.Initialize -> NServiceBus.AssemblyScanningComponent.ScanAssemblies",
        "IL2026 NServiceBus.EndpointConfiguration.FinalizeConfiguration -> NServiceBus.EndpointConfiguration.InvokeDiscoveredInitializers",
        "IL2026 NServiceBus.EndpointConfiguration.CreateDefaultMessageMapper -> NServiceBus.MessageInterfaces.MessageMapper.Reflection.MessageMapper.MessageMapper",
        "IL2026 NServiceBus.EndpointCreator.Create -> NServiceBus.InstallerComponent.Settings.AddScannedInstallers",
        "IL2026 NServiceBus.EndpointCreator.Configure -> NServiceBus.Unicast.MessageHandlerRegistry.AddScannedHandlers",
        "IL2026 NServiceBus.EndpointCreator.Configure -> NServiceBus.Features.FeatureComponent.Settings.AddScannedTypes",
        "IL2026 NServiceBus.EndpointCreator.Configure -> NServiceBus.SagaComponent.Settings.AddDiscoveredSagas",
        "IL2026 NServiceBus.EndpointCreator.ConfigureMessageTypes -> NServiceBus.Unicast.Messages.MessageMetadataRegistry.RegisterMessageTypes",
        "IL2026 NServiceBus.Unicast.Messages.MessageMetadataRegistry.GetMessageMetadata -> NServiceBus.Unicast.Messages.MessageMetadataRegistry.GetType",
        "IL2026 NServiceBus.Unicast.Messages.MessageMetadataRegistry.RegisterMessageTypeCore -> NServiceBus.Unicast.Messages.MessageMetadataRegistry.CreateMetadataWithRuntimeHierarchy",
        "IL2026 NServiceBus.TransportReceiveToPhysicalMessageConnector.ResolveEventType -> NServiceBus.TransportReceiveToPhysicalMessageConnector.LoadEventType",
        "IL2026 NServiceBus.SagaPersistenceBehavior.LoadSagaTypeFromHeader -> NServiceBus.SagaPersistenceBehavior.LoadSagaType",
        "IL2026 NServiceBus.ExpressionBasedCorrelationPropertyAccessor<TSagaData>.CreateGetter -> FastExpressionCompiler.ExpressionCompiler.CompileFast",
        "IL2026 NServiceBus.ExpressionBasedCorrelationPropertyAccessor<TSagaData>.CreateSetter -> FastExpressionCompiler.ExpressionCompiler.CompileFast",
        "IL2026 NServiceBus.ExpressionBasedMessagePropertyAccessor<TMessage>.Compile -> FastExpressionCompiler.ExpressionCompiler.CompileFast"
    ];

    // The saga reaches the saga persistence behavior and, through its expression mapping, the expression-based accessors at runtime.
    const string ConsumerProgram = """
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using NServiceBus;
        using NServiceBus.Configuration.AdvancedExtensibility;

        var configuration = new EndpointConfiguration("PackageConsumer");
        configuration.AssemblyScanner().Disable = true;
        configuration.UseSerialization<SystemJsonSerializer>().Options(new JsonSerializerOptions
        {
            TypeInfoResolver = ConsumerJsonContext.Default
        });
        var storageDirectory = Path.Combine(Path.GetTempPath(), "nservicebus-package-consumer", Guid.NewGuid().ToString("N"));
        configuration.UseTransport<LearningTransport>().StorageDirectory(Path.Combine(storageDirectory, "transport"));
        configuration.UsePersistence<LearningPersistence>().SagaStorageDirectory(Path.Combine(storageDirectory, "sagas"));
        configuration.GetSettings().Set("LearningSagaPersistence.SerializerOptions", new JsonSerializerOptions
        {
            TypeInfoResolver = ConsumerJsonContext.Default
        });
        configuration.AddMessageType<MyCommand>();
        configuration.AddHandler<MyHandler>();
        configuration.AddSaga<MySaga>();

        var endpoint = await Endpoint.Start(configuration);
        IMessageSession session = endpoint;
        await session.SendLocal<MyCommand>(new MyCommand { SomeValue = "hello" });
        await session.SendLocal<StartMySaga>(new StartMySaga { Correlation = new Correlation { Id = "saga-1" } });

        for (var i = 0; i < 100 && !(MyHandler.Invoked && MySaga.Started); i++)
        {
            await Task.Delay(100);
        }

        // Finding the started saga by its correlation property exercises the accessors compiled from the mapping expressions.
        await session.SendLocal<ContinueMySaga>(new ContinueMySaga { Correlation = new Correlation { Id = "saga-1" } });

        for (var i = 0; i < 100 && !MySaga.Correlated; i++)
        {
            await Task.Delay(100);
        }

        await endpoint.Stop();

        try
        {
            Directory.Delete(storageDirectory, recursive: true);
        }
        catch (IOException)
        {
        }

        if (!MyHandler.Invoked || !MySaga.Started || !MySaga.Correlated)
        {
            Console.Error.WriteLine($"HandlerInvoked={MyHandler.Invoked} SagaStarted={MySaga.Started} SagaCorrelated={MySaga.Correlated}");
            return 1;
        }

        Console.WriteLine("TRIM-VALIDATION-SUCCESS");
        return 0;

        [Handler]
        public class MyHandler : IHandleMessages<MyCommand>
        {
            public static bool Invoked;

            public Task Handle(MyCommand message, IMessageHandlerContext context)
            {
                Invoked = true;
                return Task.CompletedTask;
            }
        }

        [Saga]
        public class MySaga : Saga<MySagaData>, IAmStartedByMessages<StartMySaga>, IHandleMessages<ContinueMySaga>
        {
            public static bool Started;
            public static bool Correlated;

            // The source generator does not generate accessors for nested message properties, so Core compiles these mapping expressions at runtime.
            protected override void ConfigureHowToFindSaga(SagaPropertyMapper<MySagaData> mapper) =>
                mapper.MapSaga(s => s.CorrelationId)
                    .ToMessage<StartMySaga>(m => m.Correlation.Id)
                    .ToMessage<ContinueMySaga>(m => m.Correlation.Id);

            public Task Handle(StartMySaga message, IMessageHandlerContext context)
            {
                Started = true;
                return Task.CompletedTask;
            }

            public Task Handle(ContinueMySaga message, IMessageHandlerContext context)
            {
                Correlated = Data.CorrelationId == message.Correlation.Id;
                MarkAsComplete();
                return Task.CompletedTask;
            }
        }

        public class MySagaData : ContainSagaData
        {
            public string CorrelationId { get; set; } = string.Empty;
        }

        public class MyCommand : ICommand
        {
            public string SomeValue { get; set; } = string.Empty;
        }

        public class StartMySaga : ICommand
        {
            public Correlation Correlation { get; set; } = new();
        }

        public class ContinueMySaga : ICommand
        {
            public Correlation Correlation { get; set; } = new();
        }

        public class Correlation
        {
            public string Id { get; set; } = string.Empty;
        }

        [JsonSerializable(typeof(MyCommand))]
        [JsonSerializable(typeof(StartMySaga))]
        [JsonSerializable(typeof(ContinueMySaga))]
        [JsonSerializable(typeof(MySagaData))]
        public partial class ConsumerJsonContext : JsonSerializerContext
        {
        }
        """;

    sealed record PublishedConsumer(string Directory, string ProjectDirectory, string Output);

    sealed record ProcessResult(int ExitCode, string Output);
}
