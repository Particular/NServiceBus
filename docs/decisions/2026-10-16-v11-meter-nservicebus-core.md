# In v11, all NServiceBus Core metrics come from one meter named `NServiceBus.Core`

**Date:** 2026-10-16
**Pull request:** [#7972](https://github.com/Particular/NServiceBus/pull/7972)
**Related:**

- [2026-10-02 single switch for the v11 behaviors](2026-10-02-single-switch-for-v11-opentelemetry-behaviors.md) is the opt-in that this change uses
- [#8086](https://github.com/Particular/NServiceBus/pull/8086) sets the pre-v11 meter version to 0.3.0
- [2026-11-12 count processing attempts](2026-11-12-count-processing-attempts.md) replaces the successes counter that `UsageReporter` reads

## Context

Before v11, `PipelineMetrics` creates all instruments under the meter `NServiceBus.Core.Pipeline.Incoming`. The name is not correct. The instruments also measure outgoing serialization (`nservicebus.messaging.serialize_time`), sagas (`nservicebus.sagas.fetch_time`), the outbox (`nservicebus.outbox.*`) and persistence (`nservicebus.persistence.commit_time`).

Constraints:

- **The meter name is the instrumentation scope.** Users select on it in two places. An application subscribes with `AddMeter("<name>")`. Grafana dashboards, Prometheus recording rules and alerts can filter on the scope.
- **A plain rename breaks users without an error.** After an upgrade, `AddMeter` with the old name matches nothing. The application then exports no NServiceBus metrics, and no exception or log tells the user.
- **The v10 telemetry stays the default in minor releases** (ADR of 2026-10-02).
- **Usage reporting depends on the meter.** `UsageReporter` counts successfully processed messages with its own `MeterListener`. It selects the instrument by meter name and instrument name.

## Decision

1. With the switch `NServiceBus.Core.OpenTelemetry.UseV11Behavior` on, `PipelineMetrics` creates its instruments under the meter `NServiceBus.Core`, version `1.0.0` (`PipelineMetrics.MeterName`, `PipelineMetrics.MeterVersion`).
2. With the switch off (the default), the meter is `NServiceBus.Core.Pipeline.Incoming`, version `0.3.0` (`LegacyMeter` in `obsoletes-v10.cs`). In v11, `LegacyMeter` is deleted and only `NServiceBus.Core` remains.
3. **Only one meter is emitted at a time.** The `PipelineMetrics` constructor checks the switch once and creates all instruments under one of the two names.
4. The version `1.0.0` is the same as the version of the ActivitySources under the switch (`ActivitySources.Version`). Thus a consumer can identify the v11 metrics and traces in the same way.
5. `UsageReporter` reads from the meter that matches the switch. With the switch on, it reads `nservicebus.messaging.processing_attempts` from `NServiceBus.Core` and ignores measurements with `error.type`. With the switch off, it reads `nservicebus.messaging.successes` from `NServiceBus.Core.Pipeline.Incoming`.

## Consequences

- A user who turns on the switch must also change `AddMeter`. If not, the application exports no NServiceBus metrics. Mitigations: the startup diagnostics write `UseV11Behavior`. #7972 lists an upgrade guide entry for the scope change as a follow-up in the docs. A `MeterProvider` can also subscribe to both names. Only one name emits, so this gives no duplicate series, and it works before and after the switch.
- Dashboards, recording rules and alerts that filter on the scope stop matching at the switch. Accepted: this is the reason the rename is an opt-in and not a change in a minor release. Users fix these when they adopt the switch. #8044 uses this cost: because users rebuild their dashboards at the switch, it changes the counters at the same time.
- `UsageReporter` uses its own `MeterListener`. Usage reporting thus does not depend on the `MeterProvider` of the user, and the switch does not stop it. The v11 instrument counts some messages that the pre-v11 counter did not count, for example outbox duplicates. The ADR of 2026-11-12 describes this difference.
- Tests must listen to the name that matches the switch. `TestingMetricListener.NServiceBusMeterName` selects it. `MeterTests.Verify_MeterAPI_v11` approves the v11 name and version. In v11, the helper becomes a constant.
- Other packages can have the same naming problem. #7972 lists `NServiceBus.TransactionalSession` and `NServiceBus.Envelope.CloudEvents` as a follow-up. The result of that check is not recorded.
- The pre-v11 version went from 0.2.0 (last stable) to 0.3.0 and then 0.4.0 in one release cycle with no release.
  #8086 set it back to 0.3.0, because one increase from the last stable version is sufficient.

## Alternative approaches

### Emit the metrics under both names during the transition

Users could then change `AddMeter` and dashboards at a time of their choice. Rejected in #7972: an application that subscribes to both names gets every series two times. This doubles the counts and the cardinality.

### A dedicated `InstrumentationOptions` property for the meter name

A property gives a code-level opt-in for only this change. Rejected in #7972: the `UseV11Behavior` switch already controls every other v11 OpenTelemetry change. A second opt-in lets a user get a mix of v10 and v11 telemetry.

### Keep the old name

No user must change configuration. This is credible because the name is only a label. It was not selected: the name tells users that the meter measures only the incoming pipeline. A major version permits a breaking change of the scope, and the switch lets users adopt it before v11.
