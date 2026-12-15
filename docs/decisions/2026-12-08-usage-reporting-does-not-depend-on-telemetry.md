# Usage reporting throughput counting does not depend on the OpenTelemetry metrics

**Date:** 2026-12-08
**Pull request:** [#8091](https://github.com/Particular/NServiceBus/pull/8091)
**Related:**

- [#7974](https://github.com/Particular/NServiceBus/pull/7974) added `UsageReporter`, which read the metrics
- [2026-10-16 v11 meter `NServiceBus.Core`](2026-10-16-v11-meter-nservicebus-core.md) changes the meter name under the switch
- [2026-11-12 count processing attempts](2026-11-12-count-processing-attempts.md) replaces the successes counter under the switch
- [2026-11-17 traces show the physical flow](2026-11-17-traces-follow-the-physical-flow.md) states that the telemetry describes physical activity

## Context

Usage reporting sends the number of processed messages of an endpoint to ServiceControl. Customers are billed on this number.

The OpenTelemetry instrumentation of NServiceBus describes the physical behavior: each receive, each processing attempt, each dispatch (ADR of 2026-11-17). Usage reporting counts logical processing: a business message that the endpoint processed to completion. The two numbers are different by design. One logical message can cause many physical attempts: immediate retries, delayed retries, ServiceControl retries, and outbox duplicates after a failure between the outbox commit and the dispatch. Customers must pay for the logical message one time, not for each attempt.

[#7974](https://github.com/Particular/NServiceBus/pull/7974) counted the messages with a `MeterListener` on `nservicebus.messaging.successes` of the meter `NServiceBus.Core.Pipeline.Incoming`. No ADR or pull request discussion records this choice. The metrics existed and gave the count.

Constraints:

- **Telemetry is physical, usage is logical.** A count that follows the telemetry follows the physical attempts. Each change that makes the telemetry a better description of the physical behavior moves such a count away from the logical number.
- **The v10 count is the reference.** `nservicebus.messaging.successes` counts a message that the receive pipeline processes successfully. It counts an outbox duplicate only when the duplicate dispatches stored operations. A duplicate without operations is not counted.
- **The v11 metrics count other messages.** Under the switch `NServiceBus.Core.OpenTelemetry.UseV11Behavior`, the meter is `NServiceBus.Core` (ADR of 2026-10-16) and `nservicebus.messaging.processing_attempts` replaces `successes` (ADR of 2026-11-12). An attempt without `error.type` includes every outbox duplicate. A listener that follows the metrics thus increases the reported usage by the number of outbox duplicates when the user turns on the switch.
- **Only one meter is emitted at a time** (ADR of 2026-10-16). Under the switch, the v10 instrument does not exist.
- **A `MeterListener` sees every endpoint in the process.** `UsageReporter` had to filter measurements on the queue tag to count only its own endpoint.
- **The metrics change for telemetry reasons.** Instrument names, tags and recording points follow the OpenTelemetry guidance and the physical-flow rule. Each such change can change the billed number without anyone noticing.

## Decision

1. Usage reporting counts logically successful processings i.e., individual business-level messages, and does not use OpenTelemetry. An internal `UsageReportingMessageCounter` counts the processed messages. `ReceiveComponent` registers one instance for each endpoint.
2. `TransportReceiveToPhysicalMessageConnector` increments the counter next to each of the two calls that record a successfully processed message: one for endpoints without the outbox, one for endpoints with the outbox. With the outbox, it increases only after successfully dispatching all stored outgoing operations. This is the v10 rule, with and without the switch. So an attempt that fails between the outbox commit and the dispatch doesn't count, and the duplicate that completes the dispatch does. A duplicate of an already dispatched message does not count. With the outbox, each logical message thus counts one time. Without the outbox, a message that the transport delivers again after successful processing is processed again and counts again. This is the same as in v10, because the endpoint really processes it again.
3. `UsageReporter` reads the counter. It does not use a `MeterListener` and does not filter on the queue tag.
4. Usage reporting is not supported for send-only endpoints. A send-only endpoint processes no messages, so it has no usage to report. When the user turns on usage reporting for a send-only endpoint, `ReportUsageInformationToPlatform` throws an `InvalidOperationException` at start. The message tells the user to remove one of the two configurations. The feature does not use a prerequisite: the user turns on the feature explicitly, and a prerequisite would disable it without an error.

## Consequences

- The reported usage is the same as in v10, with and without the switch. A change to the metrics, to the `MeterProvider` of the user, or to the switch does not change it.
- Under the switch, the usage and the metrics can show different numbers: successful attempts minus usage = outbox duplicates without operations. Accepted: the metrics describe physical attempts, the usage describes logical processing. This ADR records the difference so that a support question about it has an answer.
- The counter and the metrics are recorded side by side in the connector, and nothing forces them to stay in step. Mitigation: connector tests cover a processed message with and without the outbox, a failed message, and an outbox duplicate with and without operations.
- A send-only endpoint that turns on usage reporting fails at start with a clear message. Before #8091, it also failed, but only because `context.Receiving.LocalQueueAddress` is not available on a send-only endpoint. No decision about send-only endpoints was recorded.
- In v11, the `successes` instrument is deleted. Usage reporting is not affected.

## Alternative approaches

### Keep the `MeterListener` and add a tag that marks outbox duplicates

The metrics stay the single source of the count. Rejected: it adds a tag to the public telemetry only for billing. The count still depends on the meter name, the instrument name, the tag and the switch, and the queue tag filter stays.

### Read the v10 successes counter with and without the switch

The v10 count stays without new code paths. Rejected: under the switch, only `NServiceBus.Core` is emitted. The v10 instrument would have to be emitted under the switch only for usage reporting, and it is deleted in v11.

### Count in an incoming pipeline behavior

A behavior is a common extension point and needs no change to the connector. Rejected: the connector handles an outbox duplicate itself and does not call the rest of the pipeline. A behavior after the connector cannot see a duplicate that dispatches stored operations, and a behavior before it cannot tell a duplicate from a new message. The count would differ from v10.

### Report zero usage from send-only endpoints

A send-only endpoint sends a usage report with zero processed messages at each interval. ServiceControl then knows that the endpoint exists. The change is small: the service platform channel works without a receive address, and only the counter is missing. Not chosen in #8091: no requirement for send-only endpoints in the usage data is known, and heartbeats already report send-only endpoints. A report would also need a field that tells "does not receive" from "received nothing". A later change can remove the exception and add this report.
