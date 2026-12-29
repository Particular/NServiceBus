# Engineering context

## About this repository

NServiceBus is the core library of the Particular Service Platform, producing the NServiceBus NuGet package. It provides the abstractions for transports and persistence, the message processing pipeline, sagas, the outbox, recoverability, serialization, and hosting integration.

- `src/` — NServiceBus.Core, transport and persistence test doubles, acceptance tests, and samples-as-tests
- `.github/workflows/` — CI pipelines (build and test, code analysis, release, dependency updates)

## Start here

- [NServiceBus documentation](https://docs.particular.net/nservicebus/) — public documentation entry point
- [README.md](../README.md) — how to build NServiceBus locally
- [Contributing](https://docs.particular.net/platform/contributing) — contribution process
- [NServiceBus Quick Start](https://docs.particular.net/tutorials/quickstart/) — first tutorial for building with NServiceBus
- [Samples](https://docs.particular.net/samples/) — worked examples of NServiceBus features
- [Platform NuGet packages](https://docs.particular.net/nservicebus/platform-nuget-packages) — where to find every published package

## Architecture and design

This section points to sources that explain why the repository is designed the way it is. Each entry says which question it answers. How-to material stays in the pages linked under Start here.

- [Unwrap envelopes in Core before the incoming pipeline](decisions/2025-10-01-unwrap-envelopes-in-core-before-the-incoming-pipeline.md) — why envelope handlers run in Core between the transport and the incoming pipeline, rather than in each transport, in a pipeline behavior, or in a translation endpoint
- [No OpenTelemetry SDK dependency or defaults in Core](decisions/2026-12-14-no-opentelemetry-sdk-dependency-or-defaults.md) — why Core emits telemetry only through `System.Diagnostics`, ships no OpenTelemetry registration extension method or package, and treats the source and meter names as the public contract
- [One feature switch gates Core's reflection-based features](decisions/2026-12-16-one-feature-switch-for-reflection-based-features.md) — why one positive `NServiceBus.IsReflectionEnabled` feature switch, turned off by the build targets for trimmed and Native AOT executables, gates assembly scanning, type loading by name, hierarchy inference, the `Reflection.Emit` mapper, and FastExpressionCompiler, rather than suppressions justified by dynamic code support or a strict mode computed per endpoint

## For downstream components

These pages describe what core expects from, and guarantees to, transports, persisters, serializers, envelope handlers, and native integrations. Downstream repositories link to this section from their own `docs/README.md`, so add each new contract page here.

- [Acceptance test time limits](acceptance-test-time-limits.md) — how long the shared acceptance tests allow each scenario phase, including endpoint setup and shutdown, and why shipped tests do not use `[CancelAfter]`
- [Enclosed message types](enclosed-message-types.md) — what format `NServiceBus.EnclosedMessageTypes` has, and how core resolves its entries to message types with and without dynamic type loading
- [Envelope handlers](envelope-handlers.md) — what core guarantees to an `IEnvelopeHandler` about order, fallback, the body buffer's lifetime, and which receivers unwrap, and what recoverability and audit see of an unwrapped message
- [Infrastructure setup](infrastructure-setup.md) — what `HostSettings.SetupInfrastructure` and `sendingAddresses` contain, why sending addresses and error queues bypass `ToTransportAddress`, which native resources a transport creates when installers are enabled, how the publish/subscribe topology divides into event topics and subscriptions, what subscribing and unsubscribing create and delete, and why subscribers create event topics
- [Logging](logging.md) — why components can rely on a `Microsoft.Extensions.Logging.ILoggerFactory` being registered for every endpoint, and where that guarantee does not hold
- [Message dispatchers](message-dispatchers.md) — what core expects from an `IMessageDispatcher` for batching, dispatch consistency, delivery properties, and replayed operations
- [Message receivers](message-receivers.md) — what core expects from an `IMessageReceiver` for concurrency, changing concurrency, stopping, cancellation, and long-running handlers, and what core calls when an endpoint does not reach the running state
- [Recoverability](recoverability.md) — what core expects from a transport when `OnMessage` fails: building the `ErrorContext`, counting failures, acting on `ErrorHandleResult`, dispatching from `OnError`, and handling an `OnError` failure
- [Saga timeout management](saga-timeout-management.md) — what an `ISagaTimeoutPersister` must guarantee, how the firing check treats stale and legacy timeout messages, and what the opt-outs, reporting and control receiver do
- [Serializers](serializers.md) — when Core creates and calls an `IMessageSerializer`, how it chooses one for an incoming message, which messages it does not deserialize, and what it expects from `Serialize` and `Deserialize`
- [Trimming and Native AOT](trimming-and-aot.md) — what Core supports under trimming and Native AOT, how CI verifies it, which reflection-based features the `NServiceBus.IsReflectionEnabled` switch gates, which members multicast routing preserves, how outbox replay resolves event types, and when downstream components should claim compatibility or only enable the analyzers

## Guidelines

- [Generated code](guidelines/generated-code.md) — applies to every change to source text emitted by the generators and interceptors in `src/NServiceBus.Core.Analyzer`: qualify every type and namespace reference with `global::`
- [Hidden public APIs](guidelines/editor-browsable.md) — applies to every change under `src/` that adds or edits a public API or its `[EditorBrowsable(EditorBrowsableState.Never)]` attribute: hide only APIs users should not call, and keep APIs that only generated code calls binary compatible until the next major version
- [Public wording](guidelines/public-wording.md) — applies to every change under `src/` that adds or edits user-visible text: write "NServiceBus", not "Core", outside regular comments and constants that contain `NServiceBus.Core`

## Decisions and rationale

- [Architecture and design decisions](decisions/)

### Decisions recorded in pull requests

A pull request is listed here only when it is the canonical record for a decision area. It establishes a durable constraint or convention, or rejects an alternative likely to return, and no `docs/` file or ADR covers it. Bug fixes and routine changes are not listed. Find them with `git log` and `gh pr view`.

- The trimming and NativeAOT support strategy spans multiple coordinated changes rather than one switch — [#7929](https://github.com/Particular/NServiceBus/pull/7929)
- Object-overload `Send`/`Publish`/`Reply` calls keep runtime-type routing by default; the trimming-safe path is opt-in through explicit generic or `Type` overloads — [#7889](https://github.com/Particular/NServiceBus/pull/7889)
- Message metadata resolves without reflection-based assembly scanning so it stays trimming-safe — [#7918](https://github.com/Particular/NServiceBus/pull/7918)
- Generated saga accessors use direct property access and keep an `UnsafeAccessor` only for accessors generated code can't call or whose obsolete or experimental diagnostics a pragma can't suppress, so they compile under the C# 15 updated memory safety rules — [#7953](https://github.com/Particular/NServiceBus/pull/7953)
- Startup diagnostics sections carry explicit `JsonTypeInfo<T>` metadata to avoid reflection-based serialization under NativeAOT — [#7882](https://github.com/Particular/NServiceBus/pull/7882)
- Out-of-slot logging is routed through a DI-registered ambient `AsyncLocal` factory instead of mutating `LogManager` global state — [#7758](https://github.com/Particular/NServiceBus/pull/7758)
- `ContextBag`/`BehaviorContext` store pipeline context values in a fixed-size inline array instead of a lazily allocated dictionary — [#7823](https://github.com/Particular/NServiceBus/pull/7823)
- `DispatchProperties`/`ReceiveProperties` keep well-known keys in dedicated fields instead of a plain `Dictionary<string,string>` — [#7843](https://github.com/Particular/NServiceBus/pull/7843)
- Metric tags are customized per instrument from inside the pipeline through `IMetricsTags`; deriving tags from the ambient `Activity` was rejected — [#7912](https://github.com/Particular/NServiceBus/pull/7912)
- Queue and discriminator metric tags are omitted for send-only endpoints, and the endpoint name belongs on the OpenTelemetry resource, not on a tag — [#7936](https://github.com/Particular/NServiceBus/pull/7936)
- Host id generation and the learning saga persister use an XxHash128-based `DeterministicGuid`, with the legacy MD5 path kept behind an `AppContext` switch until removal in v12 — [#7723](https://github.com/Particular/NServiceBus/pull/7723)
- OpenTelemetry baggage propagation through `DistributedContextPropagator` is gated behind an `AppContext` switch until v11 to keep rolling upgrades compatible — [#7825](https://github.com/Particular/NServiceBus/pull/7825)
- Trace-continuation behavior for delayed messages is configurable — [#7845](https://github.com/Particular/NServiceBus/pull/7845)

Keep this index current when a canonical source is added, replaced, or retired; link, do not copy.
