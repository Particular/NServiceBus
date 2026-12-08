# Processing time and critical time are recorded in the outbox connector

**Date:** 2024-07-15
**Pull request:** [#7097](https://github.com/Particular/NServiceBus/pull/7097) (processing time, critical time after dispatch), [#7095](https://github.com/Particular/NServiceBus/pull/7095) (critical time); Platform record in [Platform#857](https://github.com/Particular/Platform/pull/857)
**Related:**

- [2026-09-01 metric tags travel with the message](2026-09-01-metric-tags-travel-with-the-message.md) supplies the tags of both instruments

## Context

Two histograms describe how long a message takes:

- `nservicebus.messaging.processing_time`: from the fetch of the message until it is successfully processed.
- `nservicebus.messaging.critical_time`: from the send of the message until it is processed.

`TransportReceiveToPhysicalMessageConnector` is the outbox connector. It checks the outbox for a duplicate, runs the handlers in the outbox transaction, commits, dispatches the outgoing messages and calls `SetAsDispatched`.

Constraints:

- **Duplicates.** With the outbox, a duplicate message skips the handlers. Its processing is not real work.
- **Dispatch is part of the work.** The message is not done until its outgoing messages are on the transport.
- **Commit cost can move.** With SQL, `TransactionScope` and DTC, the expensive work occurs when the transaction scope is disposed, not in `Commit`.
- **The storage seam is fixed.** Persisters implement `IOutboxStorage`. `SetAsDispatched` returns `Task`. It does not tell the caller if it was the caller that marked the entry.

## Decision

1. **Both metrics are recorded in `TransportReceiveToPhysicalMessageConnector`.** `PipelineMetrics` records them with `RecordProcessingTime` and `RecordCriticalTimeAndTotalProcessed`.
2. **Processing time stops after the outbox transaction.** The timer starts when the connector starts, before the outbox lookup. With the outbox, it stops after the outbox transaction is disposed. Without the outbox, it stops when the handlers return. In both cases it stops before dispatch.
3. **Processing time is not recorded for a duplicate.** The deduplication path skips it.
4. **Critical time is recorded after dispatch.** With the outbox, it is recorded after `SetAsDispatched`. Without the outbox, it is recorded after dispatch. The start is the `DeliverAt` header if present, else `TimeSent`.
5. **A duplicate records critical time only if it dispatches.** On the deduplication path, the connector records critical time only if the outbox entry still has transport operations. An outbox storage clears the operations when it marks the entry as dispatched (for example `AcceptanceTestingOutboxStorage`).

## Consequences

- Neither metric is recorded when processing fails. The exception leaves the connector first.
- Processing time does not include the dispatch. Critical time does. The difference shows the dispatch cost.
- Processing time includes the outbox lookup and the transaction dispose. On DTC configurations, this is where the commit work occurs.
- **Double recording of critical time is accepted.** If two threads process copies of the same message, both can find the entry not dispatched, both dispatch and both record critical time. Platform judged this race very unlikely and without effect on the overall statistics. No mitigation exists.
- A retry after a failed dispatch records critical time once. The failed attempt threw before it recorded.
- Before v11, `RecordCriticalTimeAndTotalProcessed` also increments `nservicebus.messaging.successes` with the same tags. That counter follows the same rules, including the race. With the `V11BehaviorSwitch` on, the counter does not exist; `nservicebus.messaging.processing_attempts` replaces it and is recorded in `MainPipelineExecutor`.
- Since #7943, the connector has a separate path without the outbox. It does not call `Get` or `SetAsDispatched`, so the deduplication rules apply only when the outbox is enabled.

## Alternative approaches

The point of leverage is the outbox storage seam: one return value would remove the race.

### `SetAsDispatched` returns `bool`

`SetAsDispatched` returns `true` only to the caller that changed the flag from `false` to `true`. Only that caller records critical time, so the metric is recorded once. Rejected: it changes the seam that every outbox storage implements (the Platform text calls it the transport seam). Platform considered this too complex. The race stays, as accepted under Consequences.

### Record processing time right after `Commit`

The Platform text says "just after the Outbox transaction is committed". The code stops the timer later, after the transaction scope is disposed. A code comment in the connector gives the reason: on DTC configurations the work occurs in the dispose, so a stop after `Commit` would miss it.

### Record critical time before dispatch

#7095 did this first. It recorded critical time inside the outbox transaction, after the handlers and before
`Store`. #7097 moved it after dispatch: critical time must include all the activities of processing, and the outgoing messages are part of them.
