# In v11, counters count every attempt and mark the failed ones with `error.type`

**Date:** 2026-11-12
**Pull requests:** [#8044](https://github.com/Particular/NServiceBus/pull/8044) processing attempts; [#8043](https://github.com/Particular/NServiceBus/pull/8043) envelope unwrap attempts; [#8057](https://github.com/Particular/NServiceBus/pull/8057) actual error type for a canceled attempt
**Related:**

- [2026-10-02 single switch for the v11 behaviors](2026-10-02-single-switch-for-v11-opentelemetry-behaviors.md) is the opt-in for these changes
- [2026-10-16 v11 meter `NServiceBus.Core`](2026-10-16-v11-meter-nservicebus-core.md) moves the instruments to a new scope at the same switch
- [2026-10-26 exception recording](2026-10-26-exception-recording-mode.md) defines the `error.type` value on spans
- [#8045](https://github.com/Particular/NServiceBus/pull/8045) seeds every counter with 0 at endpoint start
- [OpenTelemetry: recording errors on metrics](https://opentelemetry.io/docs/specs/semconv/general/recording-errors/#recording-errors-on-metrics)
- [2026-12-08 usage reporting does not depend on telemetry](2026-12-08-usage-reporting-does-not-depend-on-telemetry.md) keeps usage reporting off this counter

## Context

Before v11, three counters describe one processing attempt, and each counts at a different point:

- `nservicebus.messaging.successes`: `TransportReceiveToPhysicalMessageConnector`, after dispatch. An outbox duplicate counts only when it dispatches stored operations.
- `nservicebus.messaging.failures`: `MainPipelineExecutor`, when the receive pipeline throws. A guard (`IsCausedBy` the receive cancellation token) keeps a canceled attempt out. This is v10 behavior.
- `nservicebus.messaging.fetches`: `MainPipelineExecutor`, in `finally`, for every attempt, with fewer tags.

Problems:

- **One attempt can have two results.** A success counts before the outer receive pipeline completes. A transport receive behavior that throws after that point makes a failure too. #8044 found this risk in the code structure. It was not reproduced.
- **The OpenTelemetry guidance asks for one instrument.** Instrumentation records the operation on one metric and adds `error.type` only when it fails.
- **`nservicebus.envelope.unwrapped` counts only failures.** It adds 0 on success and 1 on failure. Its name and description ("Total number of unwrapping attempts") describe all attempts.

Constraint: the v10 counters stay the default in minor releases. The v11 meter (ADR of 2026-10-16) already makes users rebuild their dashboards. #8044 gives this as the reason to make the change now: the cost to users is lowest.

## Decision

With the switch `NServiceBus.Core.OpenTelemetry.UseV11Behavior` on:

1. `nservicebus.messaging.processing_attempts` (unit `{attempt}`) replaces `successes`, `failures` and `fetches`. `MainPipelineExecutor` records it once per attempt, after `receivePipeline.Invoke` completes or throws.
   - A completed pipeline counts without `error.type`. An outbox duplicate completes the pipeline, so it counts without `error.type`.
   - A pipeline that throws counts with `error.type` = `exception.GetType().FullName`.
   - A canceled attempt counts with the type of the exception that surfaced, for example `System.Threading.Tasks.TaskCanceledException`. There is no guard and no normalization (#8057).
2. `nservicebus.envelope.unwrapped` becomes `nservicebus.envelope.unwrap_attempts` (unit `{attempt}`). It adds 1 for every `IEnvelopeHandler` call, also when the handler returns `null`. A failed call has `error.type`.
3. The `error.type` value is the same on spans and metrics: the full name of the exception type.

With the switch off, the three counters and `nservicebus.envelope.unwrapped` stay as before (`obsoletes-v10.cs`).

## Consequences

- Each attempt has one result, at one point. Success rate = attempts without `error.type` / all attempts.
- Shutdown cancellations count as failed attempts. Each deployment can thus show a peak in the error rate. Accepted in #8044 so that canceled attempts stay visible. Mitigation: the documentation (docs.particular.net#8638) gives a PromQL filter. Since #8057 the filter needs at least two values, `System.OperationCanceledException` and `System.Threading.Tasks.TaskCanceledException`.
- An attempt without `error.type` includes every outbox duplicate, so this counter cannot give the billed usage. `UsageReporter` read it under the switch until #8091, and counted every duplicate. Usage reporting now has its own counter ([2026-12-08 usage reporting does not depend on telemetry](2026-12-08-usage-reporting-does-not-depend-on-telemetry.md)).
- The comment block in `obsoletes-v10.cs` still says that a canceled attempt records `System.OperationCanceledException`. This is out of date since #8057; the code and `MainPipelineExecutorProcessingAttemptsTests` record the actual type.
- The pre-v11 guard in `MainPipelineExecutor` has no effect with the switch on, because `totalFailures` is null. Two tests that run with the switch off protect it (commit 1f5e8cc19). Both are deleted in v11.
- Envelope handlers that decline a message (return `null`) and handlers that unwrap it have the same series. Accepted: #8043 found no need for a tag that separates them.

## Alternative approaches

### Keep separate success and failure counters

Same instruments as v10, and MassTransit uses this pattern. Rejected in #8044 and #8043: it does not agree with the recording-errors guidance. #8044 lists the semantic conventions, .NET, ASP.NET Core and gRPC instruments that use one instrument with a result attribute.

### Use the count of the processing time histogram

The semantic conventions do this for `messaging.process.duration`. Rejected in #8044: Datadog bills a distribution as five custom metrics per tag combination, the Azure Monitor exporter drops the buckets, and a failure does not record a processing time.

### Do not count cancellations

This prevents the error-rate peak at each deployment. It was the recommendation of the author of #8044. Rejected: the team chose to keep canceled attempts visible. Keeping `fetches` was also rejected, because cancellations were its only additional data.

### Normalize cancellation subtypes to `System.OperationCanceledException`

#8044 did this, so that one filter value removes shutdown noise. #8057 replaced it: the span records the actual
type, so the two signals disagreed and a span could not be matched to its metric point by `error.type`.

### Keep `Add(0)` on a successful unwrap

This makes the series exist before the first failure. Rejected in #8043: a count of 1 per attempt gives the same discovery with useful values. A failure has `error.type`, so it is a new series that `Add(0)` cannot create. Seeding at endpoint start (#8045) now gives the discovery.
