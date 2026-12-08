# Wrap envelopes in Core at the end of the dispatch stage

Status: Proposed. This proposal is not accepted. It records a design under investigation so that it can be reviewed before any code is written.

## Context

[Unwrap envelopes in Core before the incoming pipeline](2025-10-01-unwrap-envelopes-in-core-before-the-incoming-pipeline.md) added `IEnvelopeHandler`, which turns an incoming envelope, such as a CloudEvent, into NServiceBus headers and a body. Core has no outgoing counterpart. An endpoint that has to send a CloudEvent builds it outside NServiceBus, for example with a transport SDK.

The CloudEvents package records the requirements that a sending design has to meet in its receive-only decision. In summary:

- Every format and binding that the package receives can also be sent.
- The outgoing format is configured at three levels, each overriding the previous: an endpoint default, routing configuration by destination or message type, and the options of one send, publish, or reply.
- For sends to a queue, the destination determines the format. For publishes to a topic, the publisher does.
- Configuration covers the envelope, the content mode, the payload serializer, and the type encoding from the .NET type hierarchy to the CloudEvents `type`.
- A reply uses the envelope and serializer of the message it replies to, unless overridden. `Reply` and `ReplyToOriginator` are supported.
- Audit and monitoring messages are not wrapped by default.
- Messages handled by recoverability keep the format they arrived in, and ServiceControl retries resend the message unchanged.

Core adds its own constraints, carried over from the unwrapping decision:

- Endpoints that register no wrappers must not pay a measurable cost.
- One implementation of a format must work on every transport that can carry it.
- The seam must be removable without a breaking change.
- [Message dispatchers](../message-dispatchers.md#delivery-properties) requires that an operation can be dispatched from its `OutgoingMessage` and `DispatchProperties` alone, because the outbox replays stored operations through the batch dispatch and dispatch stages only.

### What current Core does on the outgoing path

These facts were checked against the code on `master`:

- `SerializeMessageConnector` serializes the message once with the single outgoing serializer and sets `NServiceBus.ContentType` and `NServiceBus.EnclosedMessageTypes`. Control messages skip serialization ([code](../../src/NServiceBus.Core/Pipeline/Outgoing/SerializeMessageConnector.cs)). The serializer is chosen at configuration time ([code](../../src/NServiceBus.Core/Serialization/SerializationFeature.cs)).
- `OutgoingPhysicalToRoutingConnector` writes trace context to the headers and creates the `OutgoingMessage`. The body can still change through `OutgoingMessage.UpdateBody` ([code](../../src/NServiceBus.Core/Pipeline/Outgoing/OutgoingPhysicalToRoutingConnector.cs)).
- `AttachSenderRelatedInfoOnMessageBehavior` sets `NServiceBus.TimeSent` and `NServiceBus.Version` in the routing stage, only when missing. It also runs for audit messages ([code](../../src/NServiceBus.Core/Pipeline/Outgoing/AttachSenderRelatedInfoOnMessageBehavior.cs)).
- `RoutingToDispatchConnector` creates one `TransportOperation` per routing strategy. All operations share one body. Headers and `DispatchProperties` are copied only when there is more than one strategy ([code](../../src/NServiceBus.Core/Pipeline/Outgoing/RoutingContextExtensions.cs)). Operations with default consistency go to `PendingTransportOperations` ([code](../../src/NServiceBus.Core/Pipeline/Outgoing/RoutingToDispatchConnector.cs)).
- With the outbox enabled, `TransportReceiveToPhysicalMessageConnector` stores each pending operation's message ID, headers, body, and `DispatchProperties`, and replays them for a duplicate through batch dispatch and dispatch ([code](../../src/NServiceBus.Core/Pipeline/Incoming/TransportReceiveToPhysicalMessageConnector.cs)).
- `ImmediateDispatchTerminator` calls `IMessageDispatcher.Dispatch` ([code](../../src/NServiceBus.Core/Pipeline/Outgoing/ImmediateDispatchTerminator.cs)). It is the outgoing counterpart of where `MainPipelineExecutor` runs envelope handlers.
- Audit (`RouteToAudit`), delayed retries (`DelayedRetry`), move to error (`MoveToError`), and `ForwardCurrentMessageTo` enter at the routing stage with routing contexts they create themselves. Audit and delayed retries set new `DispatchProperties`; move to error and forwarding set none ([audit](../../src/NServiceBus.Core/Audit/RouteToAudit.cs), [delayed retry](../../src/NServiceBus.Core/Recoverability/DelayedRetry.cs), [error](../../src/NServiceBus.Core/Recoverability/MoveToError.cs), [forward](../../src/NServiceBus.Core/Unicast/IncomingMessageOperations.cs)).
- User operations copy the options' `DispatchProperties` into the send, publish, or reply context ([code](../../src/NServiceBus.Core/Unicast/MessageOperations.cs)).
- `UnicastRoutingStrategy` keeps its destination private and exposes it only through `Apply()` ([code](../../src/NServiceBus.Core/Routing/UnicastRoutingStrategy.cs)). The resolved destination appears per operation as the `AddressTag`.
- `ReplyConnector` sends to the incoming `NServiceBus.ReplyToAddress`, or an explicit destination, without a routing lookup ([code](../../src/NServiceBus.Core/Routing/Routers/ReplyConnector.cs)).
- Saga data has `Originator` and `OriginalMessageId` and no other metadata ([code](../../src/NServiceBus.Core/Sagas/IContainSagaData.cs)).
- No envelope handler result tells the pipeline which format a message arrived in ([code](../../src/NServiceBus.Core/Envelopes/IEnvelopeHandler.cs)).

### Where saga persisters could store the incoming format

`ReplyToOriginator` in the incoming format needs the format stored with the saga. `ISagaPersister` receives saga data as `IContainSagaData`, which has no place for it, and a `ContextBag` in `Save`, `Update`, and `Get`. A persister can store the format only in a place outside the user's saga data properties. The table lists what each maintained persister has, checked against the default branch of each repository. The Service Fabric persister is archived and was not checked.

| Persister | How saga data is stored | Place for extra metadata | Kept when the saga is updated |
|---|---|---|---|
| Learning (Core) | One JSON file containing the saga data only ([code](../../src/NServiceBus.Core/Persistence/Learning/SagaPersister/SagaStorageFile.cs)) | None. Core owns the file format, so it can add one. | Not applicable |
| Non-durable | In-memory entry with the serialized saga data, correlation ID, and version ([code](https://github.com/Particular/NServiceBus.Persistence.NonDurable/blob/a1e3d6faee5284b06e693753a40ebf48cc3384c8/src/NServiceBus.Persistence.NonDurable/SagaPersister/SagaEntry.cs)) | None, but the entry is internal and not durable, so adding a field has no compatibility cost | Not applicable |
| SQL | Table row with a `Metadata` column that holds a JSON dictionary with `Originator` and `OriginalMessageId` ([save](https://github.com/Particular/NServiceBus.Persistence.Sql/blob/ebb6f048a5216fcf38ac0c908eff87c810c2ac4c/src/SqlPersistence/Saga/SagaPersister_Save.cs), [get](https://github.com/Particular/NServiceBus.Persistence.Sql/blob/ebb6f048a5216fcf38ac0c908eff87c810c2ac4c/src/SqlPersistence/Saga/SagaPersister_Get.cs)) | Yes. A new key in the `Metadata` dictionary needs no schema change, and the reader looks keys up by name. | Yes. Only insert writes `Metadata`; update does not touch the column ([code](https://github.com/Particular/NServiceBus.Persistence.Sql/blob/ebb6f048a5216fcf38ac0c908eff87c810c2ac4c/src/SqlPersistence/Saga/SqlDialect_MsSqlServer.cs)), so older versions keep a new key. |
| NHibernate | The saga data class is mapped to table columns by convention, `Originator` included ([code](https://github.com/Particular/NServiceBus.NHibernate/blob/b5c6a36d38e9c19b69ff18bdc01e9ce91a038001/src/NServiceBus.NHibernate/SagaPersisters/SagaModelMapper.cs)) | No. A new column or table is a schema change that users apply. | Not applicable |
| MongoDB | BSON document of the saga data plus a version element; class maps ignore extra elements ([persister](https://github.com/Particular/NServiceBus.Storage.MongoDB/blob/7b6744b9434f09244984804c72a609926566cde2/src/NServiceBus.Storage.MongoDB/Sagas/SagaPersister.cs), [storage](https://github.com/Particular/NServiceBus.Storage.MongoDB/blob/7b6744b9434f09244984804c72a609926566cde2/src/NServiceBus.Storage.MongoDB/Sagas/SagaStorage.cs)) | Yes. A new element needs no schema change. | No. Update replaces the whole document from the saga data, so the persister has to read the element on `Get` and write it again. Older versions drop it on their first update. |
| Cosmos DB | JSON document of the saga data plus a `_NServiceBus-Persistence-Metadata` object ([code](https://github.com/Particular/NServiceBus.Persistence.CosmosDB/blob/1d9b048a225854e42642195b07363485f8a79488/src/NServiceBus.Persistence.CosmosDB/Saga/SagaOperations.cs)) | Yes, as a new key in the metadata object | No. The metadata object is rebuilt on every save and replace. The persister already carries one value through the `ContextBag` for migrated sagas and would carry the format the same way. Older versions drop it on their first update. |
| DynamoDB | Item with the saga data attributes plus an `NServiceBus_Metadata` map ([code](https://github.com/Particular/NServiceBus.Persistence.DynamoDB/blob/4d53203b62b5a728712fa7e91e5dc749d0eccc26/src/NServiceBus.Persistence.DynamoDB/Saga/SagaPersister.cs)) | Yes, as a new key in the metadata map | No. The item, including the map, is rebuilt on every `Put`. Older versions drop it on their first update. |
| Azure Table | Entity with one property per saga data property ([persister](https://github.com/Particular/NServiceBus.Persistence.AzureTable/blob/e96cc6b1558a20609bc161717ac41d5a97d3fcef/src/NServiceBus.Persistence.AzureTable/SagaPersisters/AzureSagaPersister.cs), [mapping](https://github.com/Particular/NServiceBus.Persistence.AzureTable/blob/e96cc6b1558a20609bc161717ac41d5a97d3fcef/src/NServiceBus.Persistence.AzureTable/SagaPersisters/TableEntityExtensions.cs)) | Yes. Tables have no schema, and reading maps only the saga data properties. | Yes. Update writes the saga data into the entity that `Get` loaded, so an extra property stays, including with older versions. Inferred from the code, not tested. |
| RavenDB | `SagaDataContainer` document that wraps the saga data, with a schema version in the document metadata ([persister](https://github.com/Particular/NServiceBus.RavenDB/blob/09964eb52527d0de3c2d52c9bb0c2f7922ee1f5f/src/NServiceBus.RavenDB/SagaPersister/SagaPersister.cs), [container](https://github.com/Particular/NServiceBus.RavenDB/blob/09964eb52527d0de3c2d52c9bb0c2f7922ee1f5f/src/NServiceBus.RavenDB/SagaPersister/SagaDataContainer.cs)) | Yes, as a document metadata entry or a container property | Probably for a metadata entry, because update stores the container that `Get` loaded. Not verified; a container property added by a newer version would be lost when an older version loads and saves the container. |

Every persister except NHibernate can store the format without a schema change. All of them need a new release, because no contract tells a persister to store a value it does not know about. The `ContextBag` passed to `Save`, `Update`, and `Get` is the only channel between Core and a persister for such a value today. Only SQL and Azure Table keep the value when an older persister version updates the saga, which matters during a rolling upgrade.

Encoding the format into `Originator` would need no persister change, because every persister stores `Originator` as a string. It has two costs. An endpoint on an older Core version would reply to the encoded value during a rolling upgrade. And NHibernate maps `Originator` without a length, so the column probably has the NHibernate default of 255 characters, which an encoded value could exceed; this was not verified against a generated schema.

### What each candidate position can see

| Position | Destination | Intent and message type | Purpose (user, audit, retry, error, forward) | Incoming envelope format | Transport |
|---|---|---|---|---|---|
| Serialization (logical to physical) | Routing strategies only; body shared | Yes | User operations only | Not recorded | At configuration time only |
| Routing stage | Routing strategies; body shared | Intent header only; audit carries the incoming intent | Inferable from headers only | From the context chain, if recorded | No |
| End of the dispatch stage | Resolved `AddressTag` per operation | Headers | Not explicit, but a `DispatchProperties` entry set earlier survives the outbox | From the context chain, including replays, if recorded | No |
| Transport dispatcher | `AddressTag` | Headers | Headers only | Transport-specific | Yes |

No single position has everything. Only the first two know the purpose and the logical options; only the last two see the resolved destination and run on outbox replays.

## Decision

Proposed: split wrapping into a decision made early and a wrap done late.

1. **Decide early.** A step in the outgoing pipeline, after the send, publish, or reply connector has produced routing strategies and before serialization, resolves the three configuration levels into a wrap decision. The decision names the wrapper and its options, such as content mode and type encoding. Core stores it as one string entry in the operation's `DispatchProperties`. The step also selects the payload serializer for the operation (see [The serializer](#the-serializer)).
2. **Wrap late.** Core runs the wrapper per `TransportOperation` after the last dispatch-stage behavior and before `IMessageDispatcher.Dispatch`, for operations that carry a decision. The wrapper produces the transport headers and body and removes the decision entry from `DispatchProperties`.
3. **Record the incoming format.** An envelope handler that unwraps a message records its format in the transport `ContextBag`, which is the parent of the pipeline contexts ([envelope handlers](../envelope-handlers.md#inputs)). The decision step reads it for replies.
4. **Leave system messages alone.** Audit, delayed retries, move to error, forwarding, satellite recoverability, and subscription control messages never carry a decision, so they are not wrapped.

Core would expose a public interface for wrappers and a registration extension, mirroring `IEnvelopeHandler` and `AddEnvelopeHandler<T>()`, plus a public way to set the decision. [Envelope wrappers](../envelope-wrappers.md) describes the resulting contract. The API shape is not part of this proposal.

### The serializer

Choosing the serializer per destination conflicts with wrapping late, because Core serializes once before routing fans out and all operations share the body. The requirements narrow the conflict:

- A send and a reply each resolve to one routing strategy (`SendConnector`, `ReplyConnector`).
- For a publish, the publisher determines the format, so one serializer per publish is enough, even when message-driven publish/subscribe fans the publish out to several subscribers.

Proposed: select the serializer per operation in the decision step and serialize once, as today. `SerializeMessageConnector` takes the serializer from the decision instead of the single registered one, and falls back to the registered one when there is no decision. The send's destination is needed to apply routing-level configuration, so the decision step needs to read it from the `UnicastRoutingStrategy`, which today requires calling `Apply()` with a scratch dictionary or a new accessor.

Serializing per destination within one publish is not supported. If that need appears, the serialization step would have to group routing strategies by serializer and create one physical message per group.

## Consequences

- **Two places to understand.** A reader has to know that the decision and the wrap happen in different stages. Mitigation: the contract page documents both, and the decision carries the wrapper name so that a dispatched operation shows which wrapper handled it.
- **No symmetry with envelope handlers on fallback.** An envelope handler decides from the message whether it can unwrap. A wrapper cannot decide from the message whether it should wrap, so a missing or failing wrapper fails the operation instead of sending it unwrapped. Accepted: sending the wrong format to a destination configured for another one is worse than a visible failure.
- **Wrapping runs again on every outbox replay.** The outbox stores the unwrapped message and the decision. Wrappers must be deterministic: for CloudEvents, `id` comes from `NServiceBus.MessageId` and `time` from `NServiceBus.TimeSent`. Accepted, because it keeps outbox storage format-agnostic and lets a replay use a fixed wrapper. A wrapper that is not deterministic produces duplicates that a receiver's outbox does not detect; acceptance tests for each wrapper must check this.
- **The decision travels to the transport if the wrapper does not remove it.** `DispatchProperties` reach the dispatcher, and some transports store them, for example in the Amazon SQS transport message. Mitigation: Core removes the entry after wrapping, before `Dispatch`.
- **Dispatch-stage behaviors see the unwrapped message.** A transport or user behavior in the dispatch stage cannot inspect the envelope. Accepted: it keeps behaviors format-agnostic. A behavior that needs the envelope cannot be written; no such need is known.
- **Endpoints without wrappers.** The cost is one check per operation for a `DispatchProperties` key, and nothing in the decision step when no wrapper is registered. Expected to be below measurement noise; a benchmark must confirm it before acceptance.
- **Message IDs.** The CloudEvents package sets `NServiceBus.MessageId` from the CloudEvent `id` alone, while the specification makes only `source` plus `id` unique; how to handle that is an open package issue. A wrapper that writes `id` from `NServiceBus.MessageId` round-trips through the current mapping, and keeps round-tripping if the package later combines `source` and `id`, as long as the wrapper also writes a stable `source`. Accepted with that constraint on the wrapper.
- **Reply addresses.** CloudEvents defines no reply address. The package maps `source` to `NServiceBus.ReplyToAddress`, and real producers put resource paths or application IDs in `source`. This proposal does not decide where a reply goes. It only ensures that the decision step for a reply can see the incoming format. The reply destination is a package decision that is still under discussion.
- **`ReplyToOriginator` needs the format stored with the saga.** [Where saga persisters could store the incoming format](#where-saga-persisters-could-store-the-incoming-format) shows that every maintained persister except NHibernate has a place for it, but each needs a release, and a contract in Core for passing the value through the `ContextBag`. NHibernate needs a schema change. Encoding the format into `Originator` avoids persister changes but breaks replies from older Core versions during a rolling upgrade. Until then, `ReplyToOriginator` falls back to the endpoint default. This is the largest gap against the requirements. [Derive the reply format from the reply address mapping](#derive-the-reply-format-from-the-reply-address-mapping) avoids saga storage and is not chosen for now.
- **Transports differ.** Azure Service Bus maps headers to application properties and `NServiceBus.ContentType` to the native content type. RabbitMQ maps headers to AMQP 0-9-1 headers. Amazon SQS wraps outgoing messages in its own JSON by default; with `DoNotWrapOutgoingMessages` it puts all headers into one JSON message attribute, so binary content mode cannot work there without a transport change. CloudEvents 1.0.2 uses the `cloudEvents:` AMQP prefix, and the draft adds `cloudEvents_`. Accepted: a wrapper documents which bindings work on which transports, and structured mode works on all of them. A wrapper cannot detect the transport through this seam.
- **Trace context.** Core starts the incoming activity from transport headers before unwrapping, so trace context only inside an envelope is lost on the receiver. Mitigation: wrappers keep `traceparent` and `tracestate` as transport headers in every content mode, and may also write the CloudEvents distributed tracing extension.
- **Header leakage.** NServiceBus headers would travel next to a structured CloudEvent. Mitigation: the wrapper removes headers that the format must not carry and keeps the ones the transport and tracing need.
- **Receivers without an envelope handler** get `application/cloudevents+json` and fall back to the default serializer, which usually fails. Accepted: the decision is configured per destination, so the sender has to know what the receiver supports.
- **The Messaging Bridge and ServiceControl** do not run the Core pipeline and cannot wrap. The bridge forwards what it gets. Accepted, the same as for unwrapping.
- **Removability.** A package can stop registering wrappers without a Core change. Removing the interface itself needs a major version, as for `IEnvelopeHandler`.

## Alternative approaches

### Wrap at the serialization step

The serialization step knows the message type, the intent, the logical options, and that the operation is a user operation. Wrapping there would need no decision to survive the outbox, because the stored body would already be wrapped. It was not chosen because the destination is not resolved: `UnicastRoutingStrategy` hides it, and a publish may have several strategies that share one body. Wrapping there also puts the envelope into the outbox, so a fix to a wrapper does not apply to replays. This is the strongest alternative if the format turns out to depend only on the operation and message type, never on the destination.

### Wrap in the transport dispatcher

The dispatcher knows the native binding, for example AMQP application properties or SQS message attributes, so it is the only place that could produce a correct binary mode on every transport. It was not chosen because it lacks the intent and purpose of an operation, and every transport would implement every format. The unwrapping decision rejected the same option for the same reasons. It is likely to return for binary content mode, where transport-specific mapping matters most.

### An endpoint-wide switch that wraps everything

Wrap every user operation with one wrapper, and exclude audit and recoverability. It is the smallest API and needs no decision step. It was not chosen because the requirements ask for per-destination and per-operation configuration, and an endpoint that wraps everything cannot talk to endpoints that do not unwrap. The receive-only decision of the package rejected the same scope for that reason. It could be the first configuration level of this design.

### No Core change; a dispatch-stage behavior in a downstream package

A package can add a behavior to the dispatch stage today and wrap operations it recognizes. It needs no Core change and can be removed freely. It was not chosen because Core cannot guarantee that the behavior runs after every other dispatch-stage behavior, so another behavior may change headers after wrapping, and the package still needs a way to decide early that survives the outbox. It also cannot change the serializer. This option is the right vehicle for a prototype of the wrapper itself.

### Derive the reply format from the reply address mapping

Replies to a CloudEvent need a mapping from `source` to a destination, because CloudEvents defines no reply address. That mapping could also hold the envelope, content mode, and serializer. The saga already stores `source` as `Originator`, so `ReplyToOriginator` would look up `Originator` in the mapping and need no extra saga state or persister changes. `Reply` would use the same lookup and fall back to the incoming format, and an address without an entry would get a regular NServiceBus message. Rules or a function from address to route, instead of one entry per address, would keep the configuration small. A mapping change would also apply to running sagas, which allows fixing a wrong destination without migrating saga data.

It is rejected for now so that storing the format with the saga can be explored first. Its downsides:

- Only the mapping can tell an NServiceBus sender that wraps from one that does not. A system that uses CloudEvents for all communication needs an entry or a catch-all rule for every peer that expects wrapped replies; without one, `ReplyToOriginator` sends unwrapped.
- All messages with the same `source` get one reply format, even when a producer sends both structured and binary events.
- `ReplyToOriginator` would not use the format of the message that started the saga, so the requirement that a reply uses the incoming format unless overridden would have to be reworded.
- It depends on the reply mapping proposed for the CloudEvents package, which is not agreed.

It is the fallback if the saga storage prototype shows that persisters cannot store the format.

## Open questions

Ranked by how much each blocks the design, with the smallest prototype that would settle it.

1. **How does a persister receive and return the incoming format?** Without it, one requirement is not met. Most persisters have a place for the value (see [Where saga persisters could store the incoming format](#where-saga-persisters-could-store-the-incoming-format)); what is missing is the contract between Core and the persister, and a plan for NHibernate. Prototype: Core sets the format in the `ContextBag` before `Save` and reads it after `Get`. Implement it in the Learning persister and in SQL Persistence, the persister that needs the least change, and run an acceptance test where a saga started by a CloudEvent replies to the originator. If persisters cannot store it, [derive the reply format from the reply address mapping](#derive-the-reply-format-from-the-reply-address-mapping) instead.
2. **Where does a serializer chosen per operation plug in?** The proposal moves the serializer choice into a decision step before `SerializeMessageConnector`. Prototype: register two serializers, choose one per send through a send option and one per destination through routing, and check that `NServiceBus.ContentType` and the body match on the receiver, including on an outbox replay.
3. **Do audit, delayed retries, move to error, and forwarding really never carry a decision?** This is inferred from where each sets `DispatchProperties`. `ContextBag.TryGet` reads parent bags, so a decision set on an incoming context would leak. Prototype: acceptance tests that send a wrapped message from a handler that then fails, is retried, moves to error, and is audited, asserting each dispatched copy.
4. **Is the wrap deterministic across an outbox replay on every persister?** Prototype: an outbox acceptance test that dispatches, simulates a duplicate, and compares the wrapped bytes of both dispatches.
5. **How does the decision step read the send destination?** Prototype: an internal accessor on `UnicastRoutingStrategy`, used to apply a destination-level route, and a check that it covers distribution across instances.
6. **What is the cost for endpoints without wrappers?** Prototype: a BenchmarkDotNet run of the send path with and without the extra `DispatchProperties` check.
7. **Can binary content mode work on Amazon SQS?** Prototype: send a binary-mode CloudEvent through SQS with `DoNotWrapOutgoingMessages` and receive it with the package's binary handler. Expected to fail without a transport change that maps headers to individual message attributes.
8. **Does any transport keep the body after `Dispatch` returns?** This decides whether a pooled body buffer is safe. Prototype: run the transport tests with a wrapper that clears its buffer after `Dispatch` returns.
9. **Where does trace context go?** Prototype: an acceptance test with a wrapping sender and two receivers, one with the envelope handler and one with a plain CloudEvents consumer, asserting that both continue the trace.
10. **Should the correlation extension carry `NServiceBus.CorrelationId` and `NServiceBus.RelatedTo`?** The draft CloudEvents correlation extension defines `correlationid` and `causationid`. Prototype: map both in the wrapper and the envelope handler, and check a saga correlation round trip.

### Prior art to check

- Wolverine opts into CloudEvents per endpoint, structured mode only, and carries custom headers as lowercase extension attributes.
- Knative correlates replies through extension attributes routed by a broker, not through a reply address.
- The draft CloudEvents correlation extension defines `correlationid` and `causationid`.

These were not verified for this proposal.
