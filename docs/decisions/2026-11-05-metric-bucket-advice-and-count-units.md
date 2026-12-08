# Duration histograms advise seconds-scale buckets, and counters declare count units

**Date:** 2026-11-05
**Pull request:** [#8041](https://github.com/Particular/NServiceBus/pull/8041) (bucket advice), [#8042](https://github.com/Particular/NServiceBus/pull/8042) (count units)
**Related:**

- [2026-10-02 single switch for the v11 behaviors](2026-10-02-single-switch-for-v11-opentelemetry-behaviors.md) puts both changes behind `V11BehaviorSwitch`
- [2026-11-05 seed counters at endpoint start](2026-11-05-seed-counters-at-endpoint-start.md) is the last change of the same stack
- Particular/docs.particular.net#8638 documents the backend behavior

## Context

All NServiceBus duration histograms record seconds (unit `s`). Without advice, the OpenTelemetry .NET SDK uses its default boundaries `0, 5, 10, 25 … 10000`. These are meant for milliseconds. The SDK applies seconds-scale defaults only to a hard-coded list of instrument names, and no NServiceBus instrument is on it. Almost every value fell into the first bucket, so percentiles had no meaning (#8041).

The counters had no unit. The [instrument units guidance](https://opentelemetry.io/docs/specs/semconv/general/metrics/#instrument-units) asks for curly-brace annotations in the singular for counts. The messaging conventions use `{message}`.

Constraints:

- **Different bucket boundaries change the exported series.** Dashboards and recording rules that use the bucket boundaries break.
- **Views and the exponential histogram aggregation take precedence over advice.** Advice only changes the default.
- **Not all backends keep buckets or units.**

## Decision

Under the v11 behavior (`V11BehaviorSwitch`), `PipelineMetrics.CreateInstruments`:

1. **Gives each duration histogram the `ExplicitBucketBoundaries` [advisory parameter](https://opentelemetry.io/docs/specs/otel/metrics/api/#instrument-advisory-parameters).** The values come unchanged from the semantic conventions:

   | Advice | Instruments | Boundaries (s) | Source |
   |---|---|---|---|
   | `ShortDurationAdvice` | `serialize_time`, `deserialize_time`, `outbox.fetch_time`, `outbox.store_time`, `sagas.fetch_time`, `persistence.commit_time` | 0.005 … 10 | [`http.server.request.duration`](https://opentelemetry.io/docs/specs/semconv/http/http-metrics/#metric-httpserverrequestduration) |
   | `LongDurationAdvice` | `handler_time`, `processing_time`, `critical_time` | 0.01 … 300 | [`kestrel.connection.duration`](https://opentelemetry.io/docs/specs/semconv/dotnet/dotnet-kestrel-metrics/#metric-kestrelconnectionduration) |

2. **Gives each counter a count unit.** `processing_attempts` and `envelope.unwrap_attempts` use `{attempt}`. `recoverability.immediate` and `recoverability.delayed` use `{retry}`. `recoverability.error`, `outbox.duplicates` and `active_messages` use `{message}`.

The pre-v11 instruments (`CreateLegacyInstruments` in `obsoletes-v10.cs`) have neither.

## Consequences

- Backends that keep buckets get usable percentiles: Datadog, and Prometheus-compatible paths such as Azure Monitor managed Prometheus and the CloudWatch OTLP endpoint. The Azure Monitor exporter and the CloudWatch EMF exporter keep only count, sum, minimum and maximum, so the advice has no effect there. Accepted.
- The long set stops at 300 s. Datadog caps values at the top bound, so a `critical_time` above 300 s shows as 300 s in percentiles. Accepted; the docs (docs.particular.net#8638) document the cap. Users who need larger bounds can configure a View, which takes precedence over the advice.
- The bucket series change when a user turns on the switch. Mitigation: the change is behind the switch, so it comes with the other v11 metric changes and does not surprise users in a minor release.
- Units are display metadata. No backend checked in #8042 breaks on them. The Azure Monitor exporter drops them. CloudWatch EMF maps `s` to `Seconds` and sends annotations unchanged. Prometheus name translation drops annotations, so the exported names do not change.
- Datadog keeps only allow-listed annotations: it keeps `{message}` and `{attempt}`, not `{retry}`. Accepted; the semantic conventions take precedence over the list of one vendor.
- The header comment of `obsoletes-v10.cs` says that `{attempt}` is for envelope unwrapping. The code also uses it for `processing_attempts`, which #8044 added later in the same stack.
- `PipelineMetricsTests.Should_declare_a_unit_for_every_instrument` fails when a v11 instrument has no unit.

## Alternative approaches

From #8041 and #8042:

### Extend the long set with 600, 1800 and 3600 s

This covers backlogs in `critical_time`, which is the point of leverage for queue monitoring. Rejected, so that the values stay a verbatim copy of the semantic conventions. The 300 s cap is documented instead.

### One boundary set for each instrument

Rejected as unnecessary detail. Two sets cover short storage and serialization work and long message work.

### Ship the advice without the switch, as a bug fix

The SDK defaults are clearly wrong for seconds. Rejected: the advice changes the exported bucket series, so it is behind the switch, like the other v11 changes.

### `{message}` for the retry counters

This is consistent with the other counters, and Datadog keeps it. Rejected: the counters count retries, not messages.
