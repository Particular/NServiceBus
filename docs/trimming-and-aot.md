# Trimming and Native AOT

NServiceBus.Core supports trimming and Native AOT. Before publishing with `PublishTrimmed` or `PublishAot`, disable assembly scanning and register handlers, sagas, message types, and features explicitly. See [Unsupported paths](#unsupported-paths) for the remaining restrictions.

For the analyzer and interceptor changes, see [#7929](https://github.com/Particular/NServiceBus/pull/7929). [#7889](https://github.com/Particular/NServiceBus/pull/7889), [#7918](https://github.com/Particular/NServiceBus/pull/7918), [#7882](https://github.com/Particular/NServiceBus/pull/7882), [#7953](https://github.com/Particular/NServiceBus/pull/7953), and [#8115](https://github.com/Particular/NServiceBus/pull/8115) cover related changes.

## How compatibility is enforced

Release builds treat trim and AOT analyzer warnings as errors. `NServiceBus.Core.csproj` enables both analyzers through `IsAotCompatible`. Some warnings appear only when publishing an application.

### Sample endpoint

`TrimmedEndpointTests` publishes and runs `src/TrimmedEndpoint` twice. Each publish uses a separate build directory so incremental builds cannot skip analysis.

- The trimmed publish roots `NServiceBus.Core`. This tells ILLink to analyze Core even where the sample does not call it.
- The Native AOT publish analyzes only the paths the sample reaches.

Both executables check that sending an unregistered message fails and that startup diagnostics report dynamic type loading as disabled. They also verify constructor injection and enumeration of ordinary and keyed services through the keyed endpoint adapter.

Two behaviors replace message instances through the `Type` overloads of `UpdateMessageInstance` and `UpdateMessage`. They pass `LogicalMessage.MessageType`, `MessageMetadata.MessageType`, and `OutgoingLogicalMessage.MessageType`, so a publish warns if one of those properties loses its annotation. The saga handlers check that they receive the replaced instances.

The outbox scenario checks what happens when the first dispatch fails before the event reaches the transport. On immediate retry, Core reads the stored event type name and resolves it through the registry without running the publishing handler again.

The test checks the concrete type and its interfaces on the replayed multicast operation. It also checks that the handler ran once and the interface subscriber received the event once. Delivery alone would not prove that Core resolved the right type: the Learning transport can route using the message hierarchy header. Other transports can require explicit configuration for interface subscriptions.

### NuGet package

`PackageConsumerTests` packs Core and publishes a trimmed endpoint against that package. The consumer sets `PublishTrimmed` in `Directory.Build.targets`, after NuGet imports `NServiceBus.targets`. Each switch value gets a separate project directory so ILLink cannot reuse the other publish's output.

The tests use `System.Reflection.Metadata` to check that selected [reflection-based members](#reflection-based-features) exist in the packed assembly before inspecting the linked assembly. This prevents a renamed member from passing the removal check.

- **Default:** The runtime configuration must set the switch to `false`, and ILLink must remove the selected members. The test runs the endpoint and checks that it finds a started saga by its correlation property. The saga maps nested message properties, so Core must compile the mapping expressions at runtime.
- **Opt-in:** With `NServiceBusReflectionEnabled=true`, the runtime configuration must set the switch to `true`. ILLink must retain the same members and report IL2026 at exactly the expected guarded call sites.

### Publish warnings

All test publishes set `TrimmerSingleWarn=false` to report individual diagnostics.

- The rooted trimmed publish fails on any IL warning, including IL4xxx analyzer warnings.
- The Native AOT and default package publishes reject IL2xxx and IL3xxx warnings from Core and the source packages compiled into it.
- The tests check consumer code, including generated files, for IL2026 and, under Native AOT, IL3050.

`NServiceBus.props` makes `PublishTrimmed`, `PublishAot`, `IsAotCompatible`, `IsTrimmable`, and `EnableTrimAnalyzer` visible to the NServiceBus analyzers in consuming projects.

## Reflection-based features

Core enables reflection by default when the runtime switch `NServiceBus.IsReflectionEnabled` is unset. For executables published with `PublishTrimmed` or `PublishAot`, `NServiceBus.targets` sets the switch to `false` unless the project explicitly sets `NServiceBusReflectionEnabled`.

The targets mark the switch with `Trim="true"`. ILLink and the Native AOT compiler treat it as a constant and remove the guarded code when it is `false`. They remove it only for guard shapes they recognize: an `if` on the switch alone, or an early `throw` or `return`. Code that also needs dynamic code checks `RuntimeFeature.IsDynamicCodeSupported` in a nested `if`, because the tools do not reliably remove branches guarded by `&&` with another condition ([feature checks](https://github.com/dotnet/runtime/blob/main/docs/design/tools/illink/feature-checks.md)). The [decision record](decisions/2026-12-16-one-feature-switch-for-reflection-based-features.md) explains why Core uses one switch.

With reflection disabled:

- Endpoint creation fails if assembly scanning is enabled. Core cannot discover handlers, sagas, features, installers, `INeedInitialization`, or `IWantToRunBeforeConfigurationIsFinalized` by scanning.
- Core does not call `Type.GetType` to resolve enclosed message types, stored outbox event types, or saga type headers.
- Core requires a registered message hierarchy instead of inferring it at runtime.
- Core uses `TrimmingSafeMessageMapper` instead of the `Reflection.Emit` mapper. It cannot generate proxies for interfaces, and `GetMappedTypeFor(string)` returns `null`.
- Core compiles saga mapping expressions with `Expression.Compile()` instead of FastExpressionCompiler.

### Registering message hierarchies

The source generator registers the hierarchy when it intercepts `AddMessageType<TMessage>()`, `AddHandler<THandler>()`, or `AddSaga<TSaga>()`. Code that registers metadata directly can call `MessageMetadataRegistry.RegisterMessageTypeWithHierarchy`.

Registering a handler for an interface does not register its implementations. If the serializer needs a concrete event type, register that type with `AddMessageType<TMessage>()`. See [Contract versions without assembly scanning](enclosed-message-types.md#contract-versions-without-assembly-scanning).

A registration without a hierarchy fails when Core initializes the registry or processes a later registration. `MessageMetadataRegistry.RegisterMessageTypes` registers without a hierarchy and carries `[RequiresUnreferencedCode]`, so components call it only behind the `RuntimeEnvironment.IsReflectionEnabled` guard. Sending an unregistered type fails on first use. [Enclosed message types](enclosed-message-types.md) calls this strict registered-only mode.

### Resolving saga and message headers

Core looks up the saga type header by assembly-qualified name first. It then tries the full type name and assembly name, ignoring the assembly version. If distinct registered saga types share the name, Core treats the match as ambiguous. This can happen when different load contexts contain copies of the same assembly.

If the registry has no unique match, Core tries `Type.GetType` only when reflection is enabled. If Core still cannot identify a registered saga, it logs a warning and queries the persister for the saga handling the message.

`DisableDynamicTypeLoading()` is an endpoint setting that applies only to resolving `NServiceBus.EnclosedMessageTypes`. Core loads enclosed message types by name only when that setting allows it and the switch is `true`. The setting does not affect saga type resolution, outbox replay, or hierarchy inference.

### Opting into reflection

Set `NServiceBusReflectionEnabled=true` in the project to retain reflection-based code. The publish reports IL2026 for each guarded Core call site it reaches. Calls can fail at runtime if the linker removed types or members they need. No endpoint setting can restore code removed at publish time.

- **Trimmed JIT:** Use this option to keep assembly scanning while migrating to explicit registration. With `TrimMode=full`, ILLink can remove types that only scanning discovers. Root the assemblies containing those types, for example with `<TrimmerRootAssembly Include="MyEndpoint.Handlers" />`.
- **Native AOT:** The option enables loading types by name and inferring message hierarchies. Assembly scanning, the `Reflection.Emit` mapper, and FastExpressionCompiler still require dynamic code. Enabling scanning still prevents the endpoint from starting.

A trimmed JIT application can generate code at runtime. `RuntimeFeature.IsDynamicCodeSupported` therefore cannot tell you whether the application was trimmed. Verify trimmed and Native AOT publishes separately.

## Multicast routing and outbox replay

Typed publish calls preserve constructors, public properties, and interfaces for serialization and routing. Multicast routing requires only the [event type's interfaces](message-dispatchers.md#multicast-operations).

Core stores the event's assembly-qualified name with each multicast operation. Replay must resolve that name without running the publishing handler again.

1. Core checks types registered with their hierarchy for an exact assembly-qualified name.
2. If no exact entry exists, Core compares the full type name and assembly name, ignoring the version.
3. If neither lookup identifies a unique type, Core calls `Type.GetType` when reflection is enabled. Otherwise, replay throws `TypeLoadException`.

Distinct types can share an assembly-qualified name across load contexts. Core treats that name as ambiguous rather than choosing the first registration.

`MessageMetadataRegistry.GetRoutingType` implements these steps. A component that replays stored multicast operations itself, such as a persister with its own outbox behavior, calls it instead of `Type.GetType` and passes the result to `MulticastAddressTag`.

Generated registrations call `RegisterMessageTypeWithHierarchy`. Its message type parameter preserves constructors, properties, and interfaces so metadata and existing-instance messaging APIs can use the registered type, while transports still have the interfaces they inspect during replay.

In every mode, replay fails if a later deployment deletes an event type while stored operations for it are pending.

## Unsupported paths

Under trimming and Native AOT, these paths are unavailable with the default targets, because [reflection-based features](#reflection-based-features) are disabled:

- Assembly scanning for handlers, sagas, features, installers, and initializers.
- Generating concrete proxies for interface messages or mapping type names through the message mapper. This does not prevent a transport from routing a concrete event to an interface subscriber.
- Inferring missing message hierarchies at runtime.

The following public APIs carry `[RequiresUnreferencedCode]` or `[RequiresDynamicCode]`. Callers receive warnings regardless of the switch value:

- The public `AssemblyScanner`.
- Route and publisher registrations by assembly or namespace.
- The XML serializer.
- The `Reflection.Emit`-based `MessageMapper`.

## Guidance for downstream components

Downstream components are transports, persisters, serializers, and other packages that extend NServiceBus. This section defines their compatibility requirements and how to verify them. For general annotation and warning-resolution techniques, see the [Microsoft documentation](#general-trimming-and-aot-guidance) linked below.

### Mark the component compatible only when a rooted publish has no unannotated warnings

Set `<IsAotCompatible>true</IsAotCompatible>` only when consumers can use the supported APIs without trim or AOT warnings. A compatible component can still use reflection or reference incompatible assemblies. Core either marks those paths with warning attributes or removes them at publish time with a feature switch.

`[RequiresUnreferencedCode]` and `[RequiresDynamicCode]` expose unsupported paths to callers. They do not make those paths safe under trimming or Native AOT.

The analyzers check the component's own code. They can miss reflection or runtime code generation inside an unannotated dependency, such as a broker or database SDK. A clean build alone cannot establish compatibility.

To confirm that the component is compatible:

1. Create a small endpoint that uses the component. `src/TrimmedEndpoint` and `TrimmedEndpointTests` show the pattern.
2. For the trimmed publish, add the component's assembly as a `TrimmerRootAssembly` item. A [root assembly](https://learn.microsoft.com/dotnet/core/deploying/trimming/prepare-libraries-for-trimming#show-all-warnings-with-test-app) exposes paths the endpoint does not call.
3. Set `<VerifyReferenceAotCompatibility>true</VerifyReferenceAotCompatibility>` to identify references that do not declare compatibility. Verify that calls into each reference are safe or reachable only through annotated APIs.
4. Set `<TrimmerSingleWarn>false</TrimmerSingleWarn>` to see individual diagnostics instead of one warning per unmarked assembly.
5. Publish and run the endpoint with `PublishTrimmed`.
6. Publish and run it separately with `PublishAot`. Exercise each supported scenario because Native AOT analyzes only reachable paths.
7. Investigate each warning from either publish. Confirm that callers can reach the affected code only through an annotated API.
8. Run these checks in CI to catch regressions after dependency updates. Fail on any IL warning instead of filtering by source path: ILLink reports some warnings without a location, and CI builds report paths as `/_/src/...`.

Review trim and AOT warning suppressions separately. Each suppression needs a documented safety invariant and, where required, a mechanism that preserves the accessed members. Suppressing a warning does not preserve code.

### Enable the analyzers when the component cannot be marked compatible yet

When the publish check reports warnings that the component cannot yet fix or annotate, do not set `IsAotCompatible` or `IsTrimmable`. Enable the analyzers instead:

```xml
<PropertyGroup>
  <EnableTrimAnalyzer>true</EnableTrimAnalyzer>
  <EnableAotAnalyzer>true</EnableAotAnalyzer>
</PropertyGroup>
```

The analyzers flag reflection, dynamic code generation, and calls to annotated APIs without declaring the package compatible. Fix each warning or annotate the affected API so the caller sees the warning. Keep the publish checks to catch problems in dependencies.

When enabling the analyzers produces too many warnings to fix at once, record the current warnings in an approval test and require that the list only shrinks. Core used this approach before [#7929](https://github.com/Particular/NServiceBus/pull/7929) removed its approval test.

### Patterns to follow

- Call reflection-based code, such as assembly scanning, only behind `RuntimeEnvironment.IsReflectionEnabled` instead of suppressing its trim warning. Check the property alone in an `if`, an early `throw`, or a `return`, as described in [Reflection-based features](#reflection-based-features).
- Put guarded code that passes an unannotated type to an annotated parameter into its own `[RequiresUnreferencedCode]` method, and call that method behind the guard. Behind the guard the analyzers accept the mismatch, but a publish with `NServiceBusReflectionEnabled=true` keeps the code and reports it as IL2067. Inside a `[RequiresUnreferencedCode]` method the publish reports only the expected IL2026 at the call site.
- Register features explicitly with `EnableEndpointFeature<T>()`, `EnableFeature<T>()`, or `Enable<T>()` inside a feature. These APIs require a public parameterless constructor. Do not rely on assembly scanning to discover the component's features or installers.
- Serializers that accept user types should let users supply their own `JsonSerializerContext`, so that user message types are serialized with source-generated metadata.
- Resolve metadata for those types through `JsonSerializerOptions.TryGetTypeInfo` or `GetTypeInfo`, not `JsonSerializerOptions.TypeInfoResolver.GetTypeInfo`. The resolver creates new metadata on every call, while the options cache it once they are read-only, which happens when they are first used for serialization.
- When a behavior replaces a message instance without changing its logical type, pass `context.Message.MessageType` with the new instance to `UpdateMessageInstance(object, Type)` or `UpdateMessage(object, Type)`. `LogicalMessage.MessageType` and `MessageMetadata.MessageType` preserve the members those APIs require.
- Persisters that read saga data members by reflection should take the type from `SagaMetadata.SagaEntityType`. It preserves the public constructors and public properties of the saga data type. A type from `sagaData.GetType()` or from a `TSagaData` type argument carries no annotation, so look up the metadata with `SagaMetadataCollection.FindByEntity` instead. The annotation does not cover non-public members or the types of the properties. `SagaMetadata.SagaType` preserves the constructors, public methods, and interfaces of the saga type.

Adding trimming annotations without changing runtime behavior can ship in a minor release. Once a component claims compatibility, making an existing API throw when trimming or Native AOT is active is a breaking change. Before that claim, behavior under trimming is unsupported, so a minor release can replace it with an actionable failure.

## General trimming and AOT guidance

This page covers what is specific to NServiceBus. For the general techniques, such as annotating reflection, guarding dynamic code with `RuntimeFeature.IsDynamicCodeSupported`, suppressing warnings, and `System.Text.Json` source generation, see:

- [Prepare .NET libraries for trimming](https://learn.microsoft.com/dotnet/core/deploying/trimming/prepare-libraries-for-trimming)
- [Introduction to trim warnings](https://learn.microsoft.com/dotnet/core/deploying/trimming/fixing-warnings)
- [Native AOT deployment](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)

### Optional agent reference

The [`aot-trimming` skill](https://github.com/Aaronontheweb/dotnet-skills/blob/84b5beecd592a32d62c3b6f38d04a34abbf74357/skills/aot-trimming/SKILL.md) collects implementation patterns developed during the NServiceBus trimming and Native AOT work. This optional agent reference is pinned to release `v1.7.1`; NServiceBus compatibility requirements remain defined on this page.
