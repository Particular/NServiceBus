# Trimming and Native AOT

NServiceBus.Core is compatible with trimming and Native AOT. An endpoint that registers its handlers, sagas, message types, and features explicitly can be published with `PublishTrimmed` or `PublishAot`. Assembly scanning and the other paths listed below remain unsupported in those modes.

The support was completed in [#7929](https://github.com/Particular/NServiceBus/pull/7929). [#7889](https://github.com/Particular/NServiceBus/pull/7889), [#7918](https://github.com/Particular/NServiceBus/pull/7918), [#7882](https://github.com/Particular/NServiceBus/pull/7882), [#7953](https://github.com/Particular/NServiceBus/pull/7953), and [#8115](https://github.com/Particular/NServiceBus/pull/8115) cover individual areas.

## How compatibility is enforced

- `NServiceBus.Core.csproj` sets `IsAotCompatible`, which enables the trim and AOT analyzers. Release builds treat analyzer warnings as errors. Some diagnostics appear only at publish time.
- `TrimmedEndpointTests` publishes and runs `src/TrimmedEndpoint` with trimming and Native AOT. Each publish has its own build directory so incremental builds cannot skip analysis. The trimmed publish roots `NServiceBus.Core` so ILLink checks paths the sample does not use. The Native AOT publish checks the paths the sample reaches. The sample checks that an unregistered message type fails and that startup diagnostics report dynamic type loading as disabled. The sample verifies constructor injection and enumeration of ordinary and keyed services through the keyed endpoint adapter.

  The sample also runs an outbox replay. A handler in an endpoint with the outbox publishes an event to an interface subscriber in another endpoint. The subscriber receives the event because the Learning transport routes events to subscribers of their interfaces; Core does not guarantee this routing, and other transports can require configuration for it. A batch dispatch behavior fails the first dispatch before it reaches the transport, so the outbox record stays undispatched. The immediate retry finds the stored record and dispatches its operations without invoking the handler again, which resolves the stored event type name through the registry. The behavior checks that the replayed multicast operation carries the concrete event type and that the type exposes the subscribed interface. The sample also checks that the handler ran once and the subscriber received the event once. Both executables, the trimmed one and the Native AOT one, run this scenario.
- `PackageConsumerTests` packs Core and publishes a trimmed endpoint that consumes the NuGet package. The consumer sets `PublishTrimmed` in `Directory.Build.targets`, after NuGet imports `NServiceBus.targets`. The endpoint has a handler and a saga that maps nested message properties. The source generator does not generate accessors for those, so Core compiles the mapping expressions at runtime. The test publishes it once with the default targets and once with `NServiceBusReflectionEnabled` set to `true`. Each publish uses its own project directory, because ILLink reuses its output from a shared `obj` directory when only the switch value changes.
  - The default publish must have no Core warnings and must write the switch as `false` to the runtime configuration. The test reads the published `NServiceBus.Core.dll` with `System.Reflection.Metadata` and checks that ILLink removed the members of the [reflection-based features](#reflection-based-features) that the endpoint reaches. It checks the same members in the packed, untrimmed assembly first, so the check cannot pass because a member was renamed. The test then runs the endpoint, which finds a started saga by its correlation property.
  - The opt-in publish must write the switch as `true`, keep those members, and report IL2026 for exactly the Core call sites that the switch guards.
- All publishes set `TrimmerSingleWarn=false`. The rooted trimmed publish fails on any IL warning, including IL4xxx analyzer warnings. The Native AOT publish and the default package consumer publish fail on IL2xxx and IL3xxx warnings when they come from Core or from source packages compiled into it. All of them also check the consumer's call sites for IL2026 and, for Native AOT, IL3050.
- `NServiceBus.props` makes `PublishTrimmed`, `PublishAot`, `IsAotCompatible`, `IsTrimmable`, and `EnableTrimAnalyzer` visible to the NServiceBus analyzers in consuming projects.

## Reflection-based features

The `NServiceBus.IsReflectionEnabled` runtime feature switch gates Core's reflection-based features. When the switch is unset, it is `true`. For executables published with `PublishTrimmed` or `PublishAot`, `NServiceBus.targets` writes the switch as `false` with `Trim="true"` unless `NServiceBusReflectionEnabled` is set explicitly. ILLink and the Native AOT compiler then treat the switch as a constant and remove the code it guards. The [decision record](decisions/2026-12-16-one-feature-switch-for-reflection-based-features.md) explains the design.

When the switch is `false`, Core does not:

- scan assemblies, or discover handlers, sagas, features, installers, `INeedInitialization`, or `IWantToRunBeforeConfigurationIsFinalized` from scanned types;
- load types by name with `Type.GetType` for `NServiceBus.EnclosedMessageTypes`, for the event type of a replayed outbox operation, or for the saga type header;
- infer the hierarchy of a message type at runtime;
- use the `Reflection.Emit`-based `MessageMapper`. Core uses `TrimmingSafeMessageMapper`, which does not support interface-based messages and does not map type names to types with `GetMappedTypeFor(string)`;
- compile saga mapping expressions with FastExpressionCompiler. Core uses `Expression.Compile()`.

An endpoint that enables assembly scanning fails at endpoint creation when the switch is `false`. The exception names the registration APIs and the MSBuild property. With the switch off, Core resolves message metadata only for types registered with their hierarchy: `AddMessageType<TMessage>()`, `AddHandler<THandler>()`, and `AddSaga<TSaga>()` calls that the NServiceBus source generator intercepts, or `MessageMetadataRegistry.RegisterMessageTypeWithHierarchy`. A message type without a registered hierarchy, such as one registered by a call that is not intercepted, fails at endpoint creation, or when the type is registered or first used after that. [Enclosed message types](enclosed-message-types.md) calls this strict registered-only mode.

The saga persistence behavior resolves the saga type header against registered saga metadata before it loads a type: first by assembly-qualified name, then by full name and assembly name, so a different assembly version still matches. A name that distinct registered saga types share, for example copies of an assembly in different load contexts, matches no registered saga. Only when no registered saga matches, and the switch is `true`, does it fall back to `Type.GetType`. When no type resolves, the behavior logs a warning and queries the persister for the saga type that handles the message.

`DisableDynamicTypeLoading()` is an endpoint setting that applies only to resolving `NServiceBus.EnclosedMessageTypes`. Core loads enclosed message types by name only when that setting allows it and the switch is `true`. The setting does not affect saga type resolution, outbox replay, or hierarchy inference.

Setting `NServiceBusReflectionEnabled` to `true` in a trimmed or Native AOT project keeps these features. The publish then reports IL2026 for each guarded Core call site that the application reaches, and the features can fail at runtime for types or members that ILLink removed. Under Native AOT, `true` enables loading types by name and inferring hierarchies, but assembly scanning, the `Reflection.Emit` mapper, and FastExpressionCompiler still require dynamic code, so the endpoint still fails at creation when scanning is enabled.

The MSBuild property is the only way to enable assembly scanning in a trimmed application. Core has no runtime or endpoint setting that overrides the switch. The property is a migration path for trimmed JIT applications that use assembly scanning until they register handlers, sagas, and message types explicitly:

- The publish reports IL2026 warnings for Core's reflection-based features.
- It does not enable assembly scanning under Native AOT.
- Applications trim their own assemblies by default (`TrimMode=full`), so ILLink removes handlers, sagas, and message types that only assembly scanning references. Root the assemblies that contain them, for example with `<TrimmerRootAssembly Include="MyEndpoint.Handlers" />`.

The switch does not change public APIs that carry `[RequiresUnreferencedCode]` or `[RequiresDynamicCode]`, such as the public `AssemblyScanner`, route and publisher registrations by assembly or namespace, and the XML serializer. An application that calls them gets the analyzer warning at its own call site, whatever the switch value.

`RuntimeFeature.IsDynamicCodeSupported` identifies whether runtime code generation is available. It does not identify whether the application was trimmed. Verify trimmed and Native AOT publishing separately.

## Multicast routing and outbox replay

Typed publish calls preserve constructors, public properties, and interfaces for serialization and routing. Multicast routing requires only the [event type's interfaces](message-dispatchers.md#multicast-operations).

Core stores the assembly-qualified event type name for multicast operations. Outbox replay resolves that name without running the publishing handler:

1. Replay looks for a type registered with its hierarchy, by assembly-qualified name and then by full name and assembly name, so a different assembly version still matches. A name that distinct registered types share, for example copies of an assembly in different load contexts, matches no registered type. Intercepted `AddMessageType<TMessage>()` calls and generated handler registrations call `RegisterMessageTypeWithHierarchy`, whose parameter requires the interfaces that routing needs.
2. When reflection-based features are enabled, replay falls back to `Type.GetType`.
3. When reflection-based features are disabled, replay fails with a `TypeLoadException` for an event type that is not registered with its hierarchy, or whose name distinct registered types share.

In every mode, replay fails if a later deployment deletes an event type while stored operations for it are pending.

## Unsupported paths

Under trimming and Native AOT, these paths are unavailable with the default targets, because [reflection-based features](#reflection-based-features) are disabled:

- Assembly scanning for handlers, sagas, features, installers, and initializers. Assembly scanning also fails when `RuntimeFeature.IsDynamicCodeSupported` is false.
- Interface-based messages and mapping type names to types with the message mapper.
- Message types that are not registered with their hierarchy.

These public APIs carry `[RequiresUnreferencedCode]` or `[RequiresDynamicCode]`, so a trimmed or AOT application gets a warning at its call site when it uses them:

- The public `AssemblyScanner`.
- Route and publisher registrations by assembly or namespace.
- The XML serializer.
- The `Reflection.Emit`-based `MessageMapper`.

## Guidance for downstream components

Downstream components are transports, persisters, serializers, and other packages that extend NServiceBus. This section defines their compatibility requirements and how to verify them. For general annotation and warning-resolution techniques, see the [Microsoft documentation](#general-trimming-and-aot-guidance) linked below.

### Mark the component compatible only when a rooted publish has no unannotated warnings

Setting `<IsAotCompatible>true</IsAotCompatible>` tells consumers that the component produces no trim or AOT warnings, except at call sites of APIs it annotates with `[RequiresUnreferencedCode]` or `[RequiresDynamicCode]`. The component may still use reflection and reference incompatible assemblies, as long as those paths are annotated. Core is marked compatible and still contains the reflection-based paths listed above, because they are annotated or removed by a feature switch.

`[RequiresUnreferencedCode]` and `[RequiresDynamicCode]` expose unsupported paths to callers. They do not make those paths safe under trimming or Native AOT.

The analyzers check only the component's own code. A call into a referenced assembly that has no trimming annotations produces no warning, even when that assembly uses reflection or emits code at runtime. A third-party client library such as a broker or database SDK counts as a reference. A clean build is therefore not enough to claim compatibility. A package marked compatible on that basis can fail at publish time or at runtime in the consumer's application.

To confirm that the component is compatible:

1. Create a small endpoint that uses the component. `src/TrimmedEndpoint` and `TrimmedEndpointTests` show the pattern.
2. Add the component's assembly as a `TrimmerRootAssembly` item so that it is a [root assembly](https://learn.microsoft.com/dotnet/core/deploying/trimming/prepare-libraries-for-trimming#show-all-warnings-with-test-app). Without it, the publish analyzes only the code the endpoint reaches, not every path in the component.
3. Set `<VerifyReferenceAotCompatibility>true</VerifyReferenceAotCompatibility>` to get a warning for each referenced assembly that is not marked trimmable or AOT-compatible. For each reported reference, either confirm with the publish checks below that the component's calls into it are safe, or reach it only through APIs that the component annotates.
4. While investigating, set `<TrimmerSingleWarn>false</TrimmerSingleWarn>`. By default, publish reports one warning per referenced assembly that is not marked trimmable, which hides where in that assembly the problem is.
5. Publish the endpoint separately with `PublishTrimmed` and `PublishAot`, and run each published endpoint. Check that each publish produces no trim or AOT warnings outside code that only the component's annotated APIs reach. Publishing analyzes the full graph, including references that carry no annotations.
6. Run those checks in CI so that a dependency update cannot silently break compatibility.

The analyzers enabled by `IsAotCompatible` cover only a subset of the warnings that publish reports, so the publish checks are required even when the build has no warnings.

Review trim and AOT warning suppressions separately. Each suppression needs a documented safety invariant and, where required, a mechanism that preserves the accessed members. Suppressing a warning does not preserve code.

### Enable the analyzers when the component cannot be marked compatible yet

When the publish check reports warnings that the component cannot yet fix or annotate, do not set `IsAotCompatible` or `IsTrimmable`. Enable the analyzers instead:

```xml
<PropertyGroup>
  <EnableTrimAnalyzer>true</EnableTrimAnalyzer>
  <EnableAotAnalyzer>true</EnableAotAnalyzer>
</PropertyGroup>
```

These properties report warnings for the component's own code without telling consumers that the package is compatible. They flag reflection and dynamic code that the component adds, and calls to annotated APIs in Core or the BCL, such as assembly scanning. Each warning then requires a decision: fix the code, or annotate the API with `[RequiresUnreferencedCode]` or `[RequiresDynamicCode]` so that consumers see it. When the remaining blockers are removed, switching to `IsAotCompatible` is a small step.

The analyzers do not report problems inside referenced assemblies. They also do not replace a publish check. They keep the component's own code from adding new incompatible code.

When enabling the analyzers produces too many warnings to fix at once, record the current warnings in an approval test and require that the list only shrinks. Core used this approach before [#7929](https://github.com/Particular/NServiceBus/pull/7929) removed its approval test.

### Patterns to follow

- Register features explicitly with `EnableEndpointFeature<T>()`, `EnableFeature<T>()`, or `Enable<T>()` inside a feature. These APIs require a public parameterless constructor. Do not rely on assembly scanning to discover the component's features or installers.
- Serializers that accept user types should let users supply their own `JsonSerializerContext`, so that user message types are serialized with source-generated metadata.
- Resolve metadata for those types through `JsonSerializerOptions.TryGetTypeInfo` or `GetTypeInfo`, not `JsonSerializerOptions.TypeInfoResolver.GetTypeInfo`. The resolver creates new metadata on every call, while the options cache it once they are read-only, which happens when they are first used for serialization.

Adding trimming annotations without changing runtime behavior can ship in a minor release. Once a component claims compatibility, making an existing API throw when trimming or Native AOT is active is a breaking change. Before that claim, behavior under trimming is unsupported, so a minor release can replace it with an actionable failure.

## General trimming and AOT guidance

This page covers what is specific to NServiceBus. For the general techniques, such as annotating reflection, guarding dynamic code with `RuntimeFeature.IsDynamicCodeSupported`, suppressing warnings, and `System.Text.Json` source generation, see:

- [Prepare .NET libraries for trimming](https://learn.microsoft.com/dotnet/core/deploying/trimming/prepare-libraries-for-trimming)
- [Introduction to trim warnings](https://learn.microsoft.com/dotnet/core/deploying/trimming/fixing-warnings)
- [Native AOT deployment](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)

### Optional agent reference

The [`aot-trimming` skill](https://github.com/Aaronontheweb/dotnet-skills/blob/84b5beecd592a32d62c3b6f38d04a34abbf74357/skills/aot-trimming/SKILL.md) collects implementation patterns developed during the NServiceBus trimming and Native AOT work. This optional agent reference is pinned to release `v1.7.1`; NServiceBus compatibility requirements remain defined on this page.
