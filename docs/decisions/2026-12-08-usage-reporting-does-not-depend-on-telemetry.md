# Usage reporting counts processed messages without the OpenTelemetry metrics

**Date:** 2026-12-08
**Pull request:** [#8091](https://github.com/Particular/NServiceBus/pull/8091)
**Related:**

- [#7974](https://github.com/Particular/NServiceBus/pull/7974) added `UsageReporter`, which read the metrics
- [2026-10-16 v11 meter `NServiceBus.Core`](2026-10-16-v11-meter-nservicebus-core.md) changes the meter name under the switch
- [2026-11-12 count processing attempts](2026-11-12-count-processing-attempts.md) replaces the successes counter under the switch

## Context

Usage reporting sends the number of processed messages of an endpoint to ServiceControl. Customers are billed on this number.

[#7974](https://github.com/Particular/NServiceBus/pull/7974) counted the messages with a `MeterListener` on `nservicebus.messaging.successes` of the meter `NServiceBus.Core.Pipeline.Incoming`. No ADR or pull request discussion records this choice. The metrics existed and gave the count.

Constraints:

- **The v10 count is the reference.** `nservicebus.messaging.successes` counts a message that the receive pipeline processes successfully. It counts an outbox duplicate only when the duplicate dispatches stored operations. A duplicate without operations is not counted.
- **The v11 metrics count other messages.** Under the switch `NServiceBus.Core.OpenTelemetry.UseV11Behavior`, the meter is `NServiceBus.Core` (ADR of 2026-10-16) and `nservicebus.messaging.processing_attempts` replaces `successes` (ADR of 2026-11-12). An attempt without `error.type` includes every outbox duplicate. A listener that follows the metrics thus increases the reported usage by the number of outbox duplicates when the user turns on the switch.
- **Only one meter is emitted at a time** (ADR of 2026-10-16). Under the switch, the v10 instrument does not exist.
- **A `MeterListener` sees every endpoint in the process.** `UsageReporter` had to filter measurements on the queue tag to count only its own endpoint.
- **The metrics change for telemetry reasons.** Instrument names, tags and recording points follow the OpenTelemetry guidance. Each such change can change the billed number without anyone noticing.

## Decision

1. An internal `UsageReportingMessageCounter` counts the processed messages. `ReceiveComponent` registers one instance for each endpoint.
2. `TransportReceiveToPhysicalMessageConnector` increments the counter next to each of the two calls that record a successfully processed message: one for endpoints without the outbox, one for endpoints with the outbox. With the outbox, a duplicate counts only when it dispatches stored operations. This is the v10 rule, with and without the switch.
3. `UsageReporter` reads the counter. It does not use a `MeterListener` and does not filter on the queue tag.

## Consequences

- The reported usage is the same as in v10, with and without the switch. A change to the metrics, to the `MeterProvider` of the user, or to the switch does not change it.
- Under the switch, the usage and the metrics can show different numbers: successful attempts minus usage = outbox duplicates without operations. Accepted: the metrics describe processing work, the usage describes billable messages. This ADR records the difference so that a support question about it has an answer.
- The counter and the metrics are recorded side by side in the connector, and nothing forces them to stay in step. Mitigation: connector tests cover a processed message with and without the outbox, a failed message, and an outbox duplicate with and without operations.
- A send-only endpoint that turns on usage reporting fails at start with a dependency injection error, because the counter is registered only for receiving endpoints. Before, `context.Receiving.LocalQueueAddress` failed with a message about send-only endpoints. Not resolved in #8091. A feature prerequisite that rejects send-only endpoints is the follow-up.
- In v11, the `successes` instrument is deleted. Usage reporting is not affected.

## Alternative approaches

### Keep the `MeterListener` and add a tag that marks outbox duplicates

The metrics stay the single source of the count. Rejected: it adds a tag to the public telemetry only for billing. The count still depends on the meter name, the instrument name, the tag and the switch, and the queue tag filter stays.

### Read the v10 successes counter with and without the switch

The v10 count stays without new code paths. Rejected: under the switch, only `NServiceBus.Core` is emitted. The v10 instrument would have to be emitted under the switch only for usage reporting, and it is deleted in v11.

### Count in an incoming pipeline behavior

A behavior is a common extension point and needs no change to the connector. Rejected: the connector handles an outbox duplicate itself and does not call the rest of the pipeline. A behavior after the connector cannot see a duplicate that dispatches stored operations, and a behavior before it cannot tell a duplicate from a new message. The count would differ from v10.
