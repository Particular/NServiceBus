# Saga timeout management

Saga timeouts requested through a persistence that supports timeout management are stored next to the saga and can be found, rescheduled and canceled. Every public type of the feature is `[Experimental("NSBEXP0001")]`.

## Persister contract

A persistence declares `StorageType.SagasOptions.SupportsTimeoutManagement` and registers an `ISagaTimeoutPersister` next to its `ISagaPersister`. It can also register `ISagaTimeoutStartupCheck` to opt sagas out at startup, for example when its storage is not deployed, and `ISagaTimeoutRouting` when it picks storage per message.

A persister must:

- commit timeout changes in the storage session of the saga
- return payload bytes unchanged
- remove the timeouts of a saga when `ISagaPersister.Complete` removes the saga
- accept any number of timeouts per saga
- stream the timeouts from `Enumerate` instead of loading them all

Core applies the changes of a message after it saved the saga, in the order the saga made them. Reads inside the message see those pending changes. `ISagaPersister.Update` is called for every existing saga, so the concurrency control of the saga covers timeout changes.

## Timeout messages and the firing check

A managed timeout message is the timeout message of the saga with the headers `NServiceBus.SagaTimeouts.TimeoutId` and `NServiceBus.SagaTimeouts.MessageId`. The message ID changes on every reschedule. When such a message arrives, the saga persistence behavior loads the saga, then the stored timeout, and acknowledges the message when the saga or timeout is missing or the message ID differs. Otherwise the handler runs and the timeout is removed in the same save. Messages without the headers take the legacy path. The check also runs for sagas that opted out.

A reschedule dispatches a new message from the stored bytes through the routing stage of the outgoing pipeline. It does not run outgoing mutators or logical behaviors.

## Opt-outs and startup

`sagas.DisableTimeoutManagement()` and `sagas.DisableTimeoutManagement<TSaga>()` turn management off. `RequestTimeout` then sends a fire-and-forget delayed message, and the management APIs throw an exception that names the saga and the reason. The same applies on a persistence without support.

The saga source generator flags a saga that calls `FindTimeouts`, `RescheduleTimeout`, `CancelTimeout` or `GetTimeout` in its own declaration, through an assembly attribute. Calls in other partial parts or base sagas are not seen, and the runtime exception covers them. At startup Core asks the persistence which sagas it cannot manage, fails the endpoint for flagged sagas that cannot get timeout management, and logs a warning when the configuration is not atomic. The `SagaTimeoutManagement` section of the startup diagnostics lists the state per saga.

## Reporting and control

`ReportSagaTimeoutsToServiceControl()` sends the events of the `saga-timeouts/1.0` protocol to the timeout management queue as JSON, added to the outgoing operations of the message being processed. It also sends `EndpointStarted` at startup and starts a receiver on `<input queue>.control`.

The queue is the `TimeoutManagementQueue` entry of the ServiceControl connection details, supplied with `ServiceControlConnectionDetails(json)` from the `/api/connection` document, or the queue passed to `ReportSagaTimeoutsToServiceControl`. Without either, the endpoint reports nothing, starts no control receiver and logs one warning at startup.

The control receiver uses the main receive pipeline. A behavior before deserialization applies `RescheduleTimeout` and `CancelTimeout` commands with an expected version check. It runs on every endpoint whose persistence supports timeout management and rejects control messages on the main queue and other messages on the control queue as unrecoverable.

A persistence that picks storage per message and cannot route control commands sets `SagasOptions.RoutesTimeoutControlCommands` to `false`. Core then logs a warning and starts no control receiver, while events are still reported.
