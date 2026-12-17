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

The control receiver uses the main receive pipeline and a concurrency limit of one. Core deserializes control commands with its own deserializer for the content type `application/vnd.particular.control+json`, whichever serializer the endpoint uses, and handles `RescheduleTimeout` and `CancelTimeout` in two internal handlers at the handler stage. The handlers load the saga through the storage session of the handler context, check the expected version, call `ISagaPersister.Update` so the concurrency control of the saga covers the change, dispatch the rescheduled timeout message and report the outcome with the operation ID. The outbox, the storage session, batched dispatch and the behaviors of the persistence, such as a logical-stage outbox or a partition key behavior, run for control commands as for any message. An invalid body fails deserialization and goes to the error queue without retries.

The handlers are registered through an internal path of `MessageHandlerRegistry`. They are not listed by `GetHandlersFor` or `GetMessageTypes`, so they are absent from the startup diagnostics, the manifest and automatic subscriptions. A message type that has an internal handler is not passed to user handlers, so catch-all handlers do not receive control commands.

For control commands, the guard described below runs before the outbox, so a rejected message leaves no outbox record, checks the protocol version, and passes the `NServiceBus.SagaTimeouts.Routing` header to `ISagaTimeoutRouting.ApplyRouting` before the outbox or the storage session opens. When the persistence registered `ISagaTimeoutRouting` and the header is missing, the command is rejected with `routingMissing`. The behavior reports that rejection itself, because the storage session cannot be opened for the right storage without routing, so no handler can run.

Control commands carry the general `NServiceBus.InfrastructureMessage: true` header (`Headers.InfrastructureMessage`). It marks a message that Particular infrastructure, for example ServiceControl, sent and that is not a business message. It has a body and Core handles it, so it differs from `NServiceBus.ControlMessage`, which marks header-only messages such as subscriptions, and the names do not collide. `context.IsInfrastructureMessage()` (experimental, `NSBEXP0002`) on incoming contexts tells a behavior or mutator about it. The header is also promoted to the `nservicebus.infrastructure_message` span tag. Core's incoming message and transport message mutator behaviors skip infrastructure messages. User behaviors and mutators still run for them and should step aside, for example a behavior that requires a tenant header or a mutator that decrypts bodies.

The marker is only accepted on the infrastructure receiver, which is the control queue of saga timeouts. A guard at the transport receive stage runs on every endpoint that receives messages, whatever its persistence, with one header lookup and no allocation for business messages. A message with the header on any other queue, and a message without it on the control queue, is rejected as unrecoverable before any mutator or handler runs, so a sender cannot make a message skip the incoming mutators by adding the header. On an endpoint without a control receiver every message with the header is rejected.

A persistence that picks storage per message and cannot route control commands sets `SagasOptions.RoutesTimeoutControlCommands` to `false`. Core then logs a warning and starts no control receiver, while events are still reported. A persistence that implements the routing can leave the default, and its logical-stage behaviors then run for control commands.
