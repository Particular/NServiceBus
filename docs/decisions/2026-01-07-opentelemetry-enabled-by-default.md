# OpenTelemetry instrumentation is on by default; the listener is the only switch

**Date:** 2026-01-07
**Pull request:** [#7577](https://github.com/Particular/NServiceBus/pull/7577)
**Related:**

- [#6445](https://github.com/Particular/NServiceBus/pull/6445) the opt-in API `EnableOpenTelemetry()` (2022)
- [Platform#301](https://github.com/Particular/Platform/pull/301) the earlier decision "Avoid performance impact for users with disabled tracing"
- [2026-07-06 activity source per concern](2026-07-06-activity-source-per-concern.md) the sources that a user subscribes to

## Context

The Platform decision of 2022-07-15 made OpenTelemetry opt-in. A user called `EndpointConfiguration.EnableOpenTelemetry()` and also added the NServiceBus sources to the OpenTelemetry configuration: a double opt-in. The recorded reasons:

- Instrumentation costs calls, allocations and computation. Users without OpenTelemetry should not pay for it.
- The majority of users were assumed not to use OpenTelemetry yet.
- `ActivitySource.HasListeners()` and `Instrument.Enabled` cannot decide at pipeline build time. With the generic host, listeners register late in startup. NServiceBus must check at runtime, so it cannot skip the behaviors.

The Platform text also said that it is easy to make the instrumentation the default later, but a change from default to opt-in is breaking.

#7577 states the problem with the opt-in. The Platform OpenTelemetry guidelines say: "The telemetry that we do
decide to emit, should be emitted by default." The pull request also found that `EnableOpenTelemetry()` controlled only the traces. The metrics were always emitted.

## Decision

1. **The instrumentation is always on.** The `EndpointConfiguration` constructor enables `OpenTelemetryFeature`. `HostingComponent` always uses `ActivityFactory`. `NoOpActivityFactory` remains only for tests.
2. **`EnableOpenTelemetry()` is obsolete with an error from v10 and is removed in v11** (`obsoletes-v10.cs`): "OpenTelemetry is now enabled by default. This method is no longer required."
3. **There is no API to turn it off.** `OpenTelemetryFeature` is internal, so `DisableFeature<T>()` cannot name it. The user controls telemetry with the OpenTelemetry SDK: the sources and meters that it subscribes to.
4. **The cost is controlled at runtime, per span and per measurement:**
   - `ActivityFactory.StartActivityFromIncomingMessage` returns early when `HasListeners()` is false, before it parses headers. This covers the incoming and recoverability spans.
   - The outgoing and handler spans rely on `CreateActivity` and `StartActivity`, which return `null` without a listener. A handler span starts only when `Activity.Current` exists.
   - Tag work runs only when `IsAllDataRequested` is true.
   - `PipelineMetrics` checks `Enabled` on each instrument before it records.

## Consequences

- An application that subscribes to `NServiceBus.Core` but never called `EnableOpenTelemetry()` gets traces after the upgrade. Mitigation proposed in #7577: document it in the upgrade guide, and bring back a switch in a minor version if users need it.
- Existing calls to `EnableOpenTelemetry()` do not compile. The obsolete message says what to do.
- Without a listener, some work still runs on every message: `OpenTelemetrySendBehavior`, `OpenTelemetryPublishBehavior` and `PopulateRecoverabilityTraceMetadataBehavior` run, and `OutgoingPhysicalToRoutingConnector` writes the trace context of `Activity.Current`. #7577 records no measurement of this cost. Accepted in the review: the runtime checks remove the span and tag work.
- Trace context headers go on the wire whenever an ambient activity exists, for example an ASP.NET Core request, also when the application does not subscribe to `NServiceBus.Core`. No switch turns this off. #7577 does not discuss it. Open.
- Listeners can register at any time in startup. The ordering problem of the Platform decision no longer matters, because every span checks for listeners when it starts.

## Alternative approaches

The point of leverage is a check at pipeline build time that removes the behaviors when nobody listens.

### Keep the opt-in

The Platform decision of 2022. Rejected in #7577: it violates the guideline to emit telemetry by default.

### An opt-out API, `DisableOpenTelemetry()`

Implemented in #7577 and removed before merge. The review found that `EnableOpenTelemetry` was a misnomer, because it gated only the traces. A user who does not want the traces can remove the sources. A reviewer wrote: "IMHO enabling OTel should be done only via its own API and we should follow/adapt." In #6445, a reviewer had preferred an opt-out API for optimization over the double opt-in.

### Check `HasListeners()` in the feature setup and skip the behaviors

Suggested in the review of #7577. Rejected because of "too many ordering dragons": listeners can register after the endpoint is built. This is the same reason as in the Platform decision.
