# One feature switch gates Core's reflection-based features

**Date:** 2026-12-16
**Pull request:** [#8115](https://github.com/Particular/NServiceBus/pull/8115)
**Related:**

- [Trimming and Native AOT](../trimming-and-aot.md#reflection-based-features) describes the current behavior and how CI verifies it
- [#7929](https://github.com/Particular/NServiceBus/pull/7929) completed trimming and Native AOT support in Core
- [#7918](https://github.com/Particular/NServiceBus/pull/7918) resolves message metadata without reflection-based assembly scanning

## Context

Core has reflection-based features that a trimmed application cannot rely on:

- assembly scanning and the discovery of handlers, sagas, features, installers, and initializers from scanned types;
- loading types by name for `NServiceBus.EnclosedMessageTypes`, outbox replay, and the saga type header;
- inferring message hierarchies at runtime;
- the `Reflection.Emit`-based `MessageMapper`;
- FastExpressionCompiler for saga mappings.

A trimmed JIT application supports dynamic code. A condition based on `RuntimeFeature.IsDynamicCodeSupported` is therefore true in a trimmed JIT application. A warning suppression justified by that condition hides the trim warning while the reflection path stays reachable.

ILLink and the Native AOT compiler can remove a reflection path only when its guard is a value they know at publish time. A value that Core computes per endpoint at runtime, for example from endpoint configuration, is not such a value.

The trimming tools constrain how the guard works:

- ILLink and the Native AOT compiler remove a branch only when its condition is a property marked `[FeatureSwitchDefinition]` and the application sets the switch explicitly. An unset switch keeps both branches ([dotnet/runtime#96859](https://github.com/dotnet/runtime/issues/96859)).
- A property marked `[FeatureGuard(typeof(RequiresUnreferencedCodeAttribute))]` lets a guarded call to a `[RequiresUnreferencedCode]` member compile without a warning. The [feature check rules](https://github.com/dotnet/runtime/blob/main/docs/design/tools/illink/feature-checks.md) require the call to be lexically inside the guard or after an early `throw` or `return`.
- Branch removal is reliable for a synchronous method whose guard exits with an inline `throw` or a `return`. It is not reliable when the only exit is a call to a `[DoesNotReturn]` helper, or when the guard is inside an `async` method or an iterator.

`System.Text.Json` uses the same mechanism. `JsonSerializer.IsReflectionEnabledByDefault` is a feature switch that the SDK turns off for trimmed and Native AOT applications through the `JsonSerializerIsReflectionEnabledByDefault` MSBuild property.

## Decision

Core MUST gate its reflection-based features with one positive feature switch:

- The runtime switch is `NServiceBus.IsReflectionEnabled`. `RuntimeEnvironment.IsReflectionEnabled` reads it, is `true` when the switch is unset, and carries `[FeatureSwitchDefinition]` and `[FeatureGuard(typeof(RequiresUnreferencedCodeAttribute))]`. It is public so that other NServiceBus components guard with the same switch, and hidden from IntelliSense because endpoint code does not need it.
- `NServiceBus.targets` writes the switch with `Trim="true"` and defaults it to `false` for `Exe` and `WinExe` projects published with `PublishTrimmed` or `PublishAot`. An explicit `NServiceBusReflectionEnabled` property value wins. Core has no runtime or endpoint setting that overrides the switch.
- Each reflection-based member carries `[RequiresUnreferencedCode]`, and `[RequiresDynamicCode]` where it applies. Each caller calls it only inside a guard on the switch, combined with `RuntimeFeature.IsDynamicCodeSupported` for members that need dynamic code. Guards are synchronous and exit with an inline `throw` or a `return`.
- When the switch is `false` and assembly scanning is enabled, endpoint creation fails. The exception names the explicit registration APIs first and the MSBuild property second.
- Strict registered-only mode is exactly "the switch is `false`". Core does not compute it per endpoint. `DisableDynamicTypeLoading()` stays an endpoint policy that applies only to `NServiceBus.EnclosedMessageTypes`.
- The saga persistence behavior resolves the saga type header against registered saga metadata before it falls back to `Type.GetType`. A name that distinct registered saga types share matches no registered saga.
- `TrimmingSafeMessageMapper` invokes a public parameterless constructor when the message type has one.

The switch does not change public APIs that carry `[RequiresUnreferencedCode]`, such as the public `AssemblyScanner`, route and publisher registrations by assembly or namespace, and the XML serializer.

## Consequences

### Assembly scanning in trimmed applications

A trimmed JIT application that enables assembly scanning fails at endpoint creation. The exception names the registration APIs. This is accepted, because scanning in a trimmed application depends on types and members that ILLink can remove without a warning.

The `NServiceBusReflectionEnabled` MSBuild property is the migration path for such an application until it registers types explicitly. With the property set to `true`:

- the publish reports IL2026 warnings for Core's reflection-based features;
- assembly scanning still fails under Native AOT, because it requires dynamic code;
- the application must root the assemblies that contain handlers, sagas, and message types, because ILLink trims application assemblies with `TrimMode=full` by default.

### Message mapper and saga mappings

A trimmed JIT application uses `TrimmingSafeMessageMapper`, like a Native AOT application. Interface-based messages and `GetMappedTypeFor(string)` are unavailable. This is accepted, because the `Reflection.Emit` mapper reflects over members that trimming can remove. The safe mapper invokes public parameterless constructors, so concrete message types keep constructor and property initializer values.

A trimmed JIT application compiles saga mapping expressions with `Expression.Compile()` instead of FastExpressionCompiler. Generated saga accessors avoid expression compilation. The cost applies only to mappings that the source generator does not handle, once per mapping at startup. This is accepted.

### Registrations

With the switch off, a message type registered without its hierarchy fails. An example is a call to `AddMessageType<TMessage>()` that the source generator does not intercept. The exception names the generated registrations and `RegisterMessageTypeWithHierarchy`.

### Process-wide switch

The switch applies to all endpoints in one process. This is accepted, because trimming is a property of the published application. `DisableDynamicTypeLoading()` remains the per-endpoint policy.

Tests that set the switch change process-wide state. They are `[NonParallelizable]` and restore the switch to `true`. A setup fixture records the unset default before any test runs, because `AppContext` cannot unset a switch.

### Analyzer coverage

The switch property needs `#pragma warning disable IL4000`, because the analyzer cannot prove that a property that reads `AppContext` guards unreferenced code. dotnet/runtime uses the same pragma for `DefaultValueAttribute.IsSupported`.

The publish check mitigates this. `PackageConsumerTests` asserts that the default publish removes the guarded members. It also asserts that the opt-in publish reports IL2026 at exactly the 15 guarded Core call sites that its endpoint reaches. Adding a guarded site changes that list, so the test fails until the list is updated.

### Saga header resolution

Saga header resolution scans registered saga metadata when the header has no exact match, for example when it has a different assembly version. The number of sagas per endpoint is small, and an exact match uses a dictionary.

A name that distinct registered saga types share, for example copies of an assembly in different load contexts, matches no registered saga. The behavior then uses `Type.GetType` when the switch is on, and logs a warning and queries the persister for the saga type that handles the message when it is off.

## Alternative approaches

### Suppressions justified by `RuntimeFeature.IsDynamicCodeSupported`

The condition keeps Native AOT applications safe, because dynamic code is unavailable there. It hides the warnings in trimmed JIT applications and keeps the reflection paths reachable in them. It was rejected because the condition does not describe trimming.

### Suppress the warnings with a conditional `ILLink.LinkAttributes.xml`

An embedded link attributes file can apply `UnconditionalSuppressMessage` only when a feature switch has a given value. This would remove the warnings without changing the call sites. It was rejected because it suppresses warnings without removing code, the Roslyn analyzer does not read the file, and the condition lives in XML where a reader of the code does not see it. `[FeatureSwitchDefinition]` and `[FeatureGuard]` express the same condition in code, and the analyzer, ILLink, and the Native AOT compiler all check it.

### A negative strict switch with strict mode computed per endpoint

A switch such as `NServiceBus.EnableStrictRegisteredOnlyMessageMetadata`, combined with dynamic code support and the scanning setting of each endpoint, lets endpoints in one process differ. It was rejected because strict mode then depends on runtime configuration, so ILLink cannot remove the reflection paths, and an endpoint with scanning enabled keeps them reachable. A negative switch also makes the guard read as a double negation at every call site.

### Compose trim-safe and reflection-based resolvers behind an interface

Core could pick a trim-safe or a reflection-based implementation of type resolution, hierarchy inference, and message mapping in one guarded factory, and inject it into the registry, outbox replay, and the saga persistence behavior. ILLink would then remove the reflection-based implementation through one guard, and tests could inject an implementation instead of setting a process-wide switch. This is deferred. It is a larger refactoring across several components for 14 guarded call sites, and it does not remove the need for the switch. It is worth revisiting when the number of guarded sites grows or when endpoints in one process need different behavior.
