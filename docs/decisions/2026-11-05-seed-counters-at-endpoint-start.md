# Every counter records 0 once at endpoint start

**Date:** 2026-11-05
**Pull request:** [#8045](https://github.com/Particular/NServiceBus/pull/8045)
**Related:**

- [2026-10-02 single switch for the v11 behaviors](2026-10-02-single-switch-for-v11-opentelemetry-behaviors.md) puts the seeding behind `V11BehaviorSwitch`
- [2026-11-05 bucket advice and count units](2026-11-05-metric-bucket-advice-and-count-units.md) is an earlier change of the same stack
- Particular/docs.particular.net#8638 documents the backend behavior

## Context

A counter that never recorded a value does not exist in a metrics backend. Some counters rarely fire on a healthy endpoint, for example `nservicebus.recoverability.error` and `nservicebus.outbox.duplicates`. They can be missing for weeks. Until they appear, nobody can find them, build a dashboard on them, or create and test an alert on them. A query over them returns no data instead of 0.

Constraints:

- **.NET has no zero-weight histogram record.** `Record(0)` adds a real 0 s sample.
- **A measurement made before a listener subscribes is lost.**
- **Backend fallbacks differ.** PromQL `or vector(0)` works for a metric that was never reported. #8045 states, from memory and not checked against vendor docs, that Datadog `default_zero()` and CloudWatch `FILL()` only fill gaps in a metric that exists.

The Prometheus instrumentation guidance asks to initialize counters with known labels to 0 ([avoid missing metrics](https://prometheus.io/docs/practices/instrumentation/#avoid-missing-metrics)).

## Decision

Under the v11 behavior (`V11BehaviorSwitch`), `PipelineMetrics.SeedCounters` records 0 once on every counter when the endpoint starts. The seed has only the endpoint tags, `nservicebus.queue` and `nservicebus.discriminator`.

- **Seeded:** `processing_attempts`, `active_messages`, `recoverability.immediate`, `recoverability.delayed`, `recoverability.error`, `outbox.duplicates` and `envelope.unwrap_attempts`. This is independent of whether the outbox, envelope handlers or delayed retries are enabled.
- **Not seeded:** histograms, because a 0 is a real observation. `error.type`, because any value is invented.
- **Send-only endpoints are not seeded.** They have no receive pipeline and never record these counters.

The pre-v11 behavior seeds nothing.

## Consequences

- Every receiving endpoint exposes the same counters from startup. Aggregate queries return 0, not no data.
- The cost is one zero series for each counter and endpoint instance, also for features that the endpoint does not use. Accepted for a predictable set of counters.
- With cumulative temporality the zero series is exported for the life of the process. With delta temporality (always for Azure Monitor; recommended in the docs for Datadog and CloudWatch EMF) it is exported once at startup. That is sufficient to create the metric in the backend.
- Real measurements carry more tags, such as `nservicebus.message_type` and `error.type`. They form their own series. So the seed does not stop cumulative backends from dropping the first point of such a series, for example the first failure with a new `error.type` in CloudWatch EMF, cumulative Datadog or Prometheus `increase()`. Mitigation: delta temporality, documented in docs.particular.net#8638.
- `PipelineMetrics` seeds in its constructor. `ReceiveComponent` resolves it when the endpoint starts. A `MeterProvider` built after that misses the seed. Accepted: the counter then appears with its first real measurement. Correctness does not change.
- `PipelineMetricsTests` checks that the v11 behavior seeds every counter and no histogram, with only the endpoint tags, and that the pre-v11 behavior and send-only endpoints seed nothing.
- The header comment of `obsoletes-v10.cs` has the OpenTelemetry [instrument units](https://opentelemetry.io/docs/specs/semconv/general/metrics/#instrument-units) link directly after the seeding item. The link belongs to the count-units item above it (#8042). It is not guidance on seeding.

## Alternative approaches

From #8045:

### Seed only the counters of enabled features

This gives fewer zero series on endpoints without the outbox or envelopes. Rejected: seeding all counters is simpler, and every endpoint exposes the same set.

### Seed histograms too

Rejected: `Record(0)` adds a real sample. It increases the count and moves the percentiles.

### Seed a failure series

Rejected: it needs an `error.type` value. Any value, also `_OTHER` from the semantic conventions, reports an error that did not occur.

### `Add(0)` on every success

The pre-v11 envelope counter did this. Rejected: it costs a call for each message for the same benefit.

### Document backend query fallbacks, no seeding

This is the point of leverage, because it needs no code. Rejected: it only works for PromQL users.
