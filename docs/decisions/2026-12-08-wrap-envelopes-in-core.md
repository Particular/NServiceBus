# Wrap envelopes in Core for sends and publishes

Status: Proposed. This proposal is not accepted. It records a design under investigation so that it can be reviewed before any code is written.

This record covers sends and publishes. [Reply in the envelope format of the incoming message](2026-12-10-reply-in-the-incoming-envelope-format.md) covers `Reply` and `ReplyToOriginator` and builds on this one.

## Context

[Unwrap envelopes in Core before the incoming pipeline](2025-10-01-unwrap-envelopes-in-core-before-the-incoming-pipeline.md) added `IEnvelopeHandler`, which turns an incoming envelope, such as a CloudEvent, into NServiceBus headers and a body. Core has no outgoing counterpart. An endpoint that has to send a CloudEvent builds it outside NServiceBus, for example with a transport SDK.

The CloudEvents package records the requirements that a sending design has to meet in its receive-only decision. Those that apply to sends and publishes:

- Every format and binding that the package receives can also be sent, on every transport that can carry the binding.
- The outgoing format is configured at three levels, each overriding the previous: an endpoint default, routing configuration by destination or message type, and the options of one send or publish.
- For sends to a queue, the destination determines the format. For publishes to a topic, the publisher does.
- Configuration covers the envelope, the content mode, the payload serializer, and the type encoding from the .NET type hierarchy to the CloudEvents `type`.
- Audit and monitoring messages are not wrapped by default.
- Messages handled by recoverability keep the format they arrived in, and ServiceControl retries resend the message unchanged.

Core adds its own constraints, carried over from the unwrapping decision:

- Endpoints that register no wrappers must not pay a measurable cost.
- One implementation of a format must work on every transport that can carry it.
- A package that implements an envelope format must be able to be deprecated without a change to Core. The seam itself is public API, and removing it would need a major version.
- [Message dispatchers](../message-dispatchers.md#delivery-properties) requires that an operation can be dispatched from its `OutgoingMessage` and `DispatchProperties` alone, because the outbox replays stored operations through the batch dispatch and dispatch stages only.

### The outgoing path in short

[Appendix A](#appendix-a-the-outgoing-path-in-current-core) lists the code this summary rests on.

- Core serializes each outgoing message once, with the one serializer the endpoint configured, before routing fans the message out. All transport operations created from one message share the body.
- `RoutingToDispatchConnector`, at the end of the routing stage, resolves each routing strategy into a `TransportOperation` with its destination. It then dispatches the operations or adds them to the batch that the outbox stores.
- Audit, delayed retries, move to error, and forwarding enter at the routing stage with routing contexts of their own, not as children of a send or publish.
- A replayed outbox operation is dispatched from the stored headers, body, and `DispatchProperties`, without the routing stage.

### What each candidate position can see

| Position | Destination | Intent and message type | Knows that the operation is a user send or publish | Before the outbox stores it | Transport |
|---|---|---|---|---|---|
| Serialization | For a send, the logical endpoint once the router records it; for a publish, routing strategies only, with one shared body | Yes | Yes | Yes | At configuration time only |
| `RoutingToDispatchConnector` | Resolved per operation | Headers | Through the context chain, if a decision was recorded on the send or publish context | Yes | No |
| End of the dispatch stage | Resolved per operation | Headers | Only through a `DispatchProperties` entry that survives the outbox | No; runs again on every replay | No |
| Transport dispatcher | Resolved per operation | Headers | Headers only | No | Yes |

No single position has everything. Serialization knows what the operation is for but not where it goes. `RoutingToDispatchConnector` is the last position that sees the resolved destination and still runs before the outbox.

### Content modes and bindings

Every CloudEvents protocol binding that defines both content modes says that "the content mode is chosen by the sender of the event", and the receiver tells the modes apart on each message by its content type ([HTTP](https://github.com/cloudevents/spec/blob/v1.0.2/cloudevents/bindings/http-protocol-binding.md#3-http-message-mapping), [AMQP](https://github.com/cloudevents/spec/blob/v1.0.2/cloudevents/bindings/amqp-protocol-binding.md#3-amqp-message-mapping)). Choosing the mode per destination or per operation therefore conforms to the specification. No binding requires a receiver to accept binary mode; both modes are "SHOULD". The specification requires only that every implementation supports the JSON event format.

The binding follows from the protocol, and it defines what binary mode looks like: the attribute prefix, how values are encoded, and where `datacontenttype` goes. HTTP percent-encodes `ce-` header values, AMQP uses native AMQP types or canonical strings, and the Google Pub/Sub binding uses canonical strings without percent-encoding. Some protocols carry only structured mode, such as NATS before 2.2 and MQTT 3.1.1. CloudEvents defines no binding for Amazon SQS or for a SQL table.

In NServiceBus, the transport's mapping of string headers to native metadata determines the binding. `TransportDefinition` reports delayed delivery, publish/subscribe, time to be received, and transaction modes, and nothing about that mapping ([code](../../src/NServiceBus.Core/Transports/TransportDefinition.cs)).

## Decision

Proposed: decide early, wrap when the operation is created.

1. **Choose the serializer per operation.** Core lets an endpoint choose the serializer per destination, per message type, and per send or publish, as a feature of its own that works without wrappers. See [The serializer](#the-serializer).
2. **Decide early.** `SerializeMessageConnector` resolves the three configuration levels into a wrap decision when it chooses the serializer, from the same inputs: the message type that is serialized, the routing strategies, and the options of the operation. The decision is one string, `{wrapper full name}|{options}`, where the options hold settings such as content mode and type encoding. It does not name a serializer, because the serializer's content type is already in `NServiceBus.ContentType`. Core stores the decision in the `ContextBag` of the outgoing physical message context, together with the message ID, because `ContextBag.TryGet` also reads parent bags. After serialization nothing can change the message type, so the decision cannot go stale the way a decision made in a behavior in the logical message stage can. The connector tells a send from a publish by the `NServiceBus.MessageIntent` header, because the logical message context has no other indication, and skips messages that skip serialization. Replies reach the same position; [Reply in the incoming envelope format](2026-12-10-reply-in-the-incoming-envelope-format.md) covers them. The serializer spike verified this position for the serializer choice. The spike (PR #8101) verified it for the wrap decision on sends, publishes, and replies, and with a mutator that changes the message type.
3. **Wrap when the operation is created.** `RoutingToDispatchConnector` runs the wrapper for each `TransportOperation` it creates when the context chain holds a decision for the operation's message ID. It runs before the operation is dispatched or added to the batch, so the outbox stores the wrapped message and a replay dispatches the same bytes.
4. **Leave infrastructure messages alone.** Audit, delayed retries, move to error, forwarding, satellite recoverability, retry acknowledgements, and subscription control messages do not run as children of a send or publish context, so they never see a decision.

Core would expose a public interface for wrappers and a registration extension, mirroring `IEnvelopeHandler` and `AddEnvelopeHandler<T>()`, plus a public way to set the decision. [Envelope wrappers](../envelope-wrappers.md) describes the resulting contract. The API shape is not part of this proposal.

### The serializer

Today the serializer is chosen once per endpoint ([serializers](../serializers.md#choosing-a-serializer)). Choosing it per destination or per published event is useful without envelopes, for example to move one integration to a different format while the rest of the system stays on the default, so this proposal designs it as a standalone feature that the wrap decision builds on. A spike ([#8100](https://github.com/Particular/NServiceBus/pull/8100)) implemented this section without wrappers, and the points below include what it showed.

- A send resolves to one routing strategy (`SendConnector`), so its serializer can depend on its destination. The destination is the logical endpoint that routing resolved, not the transport address. When the strategy exists, distribution or `RouteToSpecificInstance` has already chosen an instance address, and the transport may have changed the queue name, so a rule for `Billing` does not match the address. `UnicastSendRouter` therefore records the logical endpoint on the `UnicastRoutingStrategy` in an internal property, at the cost of one reference field per strategy. This covers distribution across instances, `RouteToThisEndpoint`, and `RouteToSpecificInstance`. A send to an explicit address has no logical endpoint and matches only a rule for that address.
- A publish uses one serializer for all subscribers, chosen by the event type in every publish/subscribe mode. With native publish/subscribe there is one topic and one body. With message-driven publish/subscribe, one serializer per subscriber would need one serialized body per serializer. That is not supported. In subscription migration mode, the multicast operation and the unicast operations share one body as well. For envelopes, the requirement that the publisher determines the format already rules out a format per subscriber. This proposal reads that requirement as covering message-driven publishes too, which have no topic.
- Destination rules do not apply to publishes. When a destination rule matches the address of a message-driven subscriber, Core logs a warning once per event type and subscriber.
- For a send, a destination rule overrides a message type rule, because the package requirements say that the destination determines the format of a send to a queue. A message type rule applies to a send only when no destination rule matches. The spike applied the opposite order, so that a rule written for a published event also changed sends of that type to queues configured for another serializer.
- A message type rule matches the message type and the types derived from it. When several rules match, the rule for the most derived type applies. When two rules for unrelated types, such as two interfaces, match one message type, no rule is more specific. Endpoint startup fails when that happens for a message type the endpoint has registered. A message type that the endpoint does not know at startup, such as one sent with dynamic type loading, fails on its first send or publish instead.
- `SerializeMessageConnector` chooses the serializer itself, from the message type, the routing strategies, and the options of the operation, which it already has. It sets `NServiceBus.ContentType` from the chosen serializer, and uses the endpoint's serializer when nothing was chosen. The spike chose in a separate behavior in the logical message stage. Core does not order that behavior against message mutators and user behaviors in the same stage, and `UpdateMessage` can replace the message with one of another type after the choice. Choosing in the connector uses the type that is serialized and needs no value in the `ContextBag`. The spike's second iteration chose in the connector, and an acceptance test with an outgoing message mutator that replaces the message with another type gets the serializer of the replacement's rule.
- A rule and an operation option name the serializer by content type. A name can refer to the main serializer, an additional deserializer added with `AddDeserializer<T>()`, or an outgoing serializer, so a rule can choose the main serializer without a second instance, and two configurations of one serializer can coexist with different content types. When an additional deserializer has the content type of the main serializer, the name refers to the main serializer. Endpoint startup fails when:
  - a rule or option names a content type that no serializer of the endpoint has;
  - two outgoing serializers have the same content type;
  - an outgoing serializer has the content type of the main serializer. To choose the main serializer, a rule names its content type instead.
- On an endpoint that configures at least one outgoing serializer, a reply uses the serializer that the incoming message used, when the endpoint has it, unless the reply options choose another one. An endpoint that configures none keeps replying with its main serializer. This is the standalone form of [Reply in the incoming envelope format](2026-12-10-reply-in-the-incoming-envelope-format.md). A reply's routing strategy holds the reply address and no logical endpoint, so a destination rule could match a reply only by address, and an endpoint name rule would not match. `ReplyToOriginator` usually runs while the saga handles a later message, so this rule would give it the serializer of that later message, not of the message that started the saga. The spike's acceptance test shows a saga started by an XML message replying to its originator in JSON. `ReplyToOriginator` therefore keeps using the main serializer until Core has a saga metadata seam: a way for saga persisters to store and return data with a saga instance beyond `IContainSagaData`. Other planned work in Core needs the same seam, and persisters are expected to adopt it one at a time. Internal context was consulted. The saga then stores the content type of the message that started it, and `ReplyToOriginator` uses that serializer when the endpoint has it. The same seam stores the envelope format in [Reply in the incoming envelope format](2026-12-10-reply-in-the-incoming-envelope-format.md).
- Configuring an outgoing serializer also registers it as an additional deserializer, so that the endpoint can read what it sends to itself, such as `SendLocal`, saga timeouts, and events it subscribes to.
- A receiver needs the matching deserializer registered as an additional deserializer. The feature does not check that; see [Consequences](#consequences).

## Consequences

- **Two places to understand.** The decision and the wrap happen in different stages. Mitigation: the contract page describes both, and the decision names the wrapper, so an operation shows which wrapper handled it.
- **No fallback, unlike envelope handlers.** An envelope handler decides from the message whether it can unwrap it. A wrapper cannot decide from the message whether it should wrap it, so a missing or failing wrapper fails the operation instead of sending it unwrapped. Accepted: sending the wrong format to a destination configured for another one is worse than a visible failure.
- **The outbox stores the envelope.** A fix to a wrapper does not change operations that the outbox already stored. Accepted: the window is the time between storing and dispatching, and a replay sends the bytes the first attempt would have sent. Wrappers therefore do not need to produce the same output on every call for the outbox. Writing `id` from `NServiceBus.MessageId` is still required, so that a receiver's outbox recognizes duplicates. The spike (PR #8101) tests a replay with `When_outbox_replays_wrapped_operation`.
- **Dispatch-stage behaviors see the wrapped message.** No dispatch-stage behavior was found in Core, the transports, or the persisters that were checked; the behaviors that change outgoing messages, such as the Azure Service Bus native message customization and the Gateway routing, run in the routing stage. Accepted. This is an assumption: no test in the spike covers a dispatch-stage behavior.
- **Routing-stage behaviors that run after a wrap decision see the unwrapped message.** This is intended: they can change headers that the wrapper then maps.
- **Endpoints without wrappers.** `RoutingToDispatchConnector` does one `ContextBag` lookup per routing context, even when no wrapper is registered, because `SendComponent` always passes it a registry. The spike (PR #8101) measured it with BenchmarkDotNet, default job, on Apple M3 Max with .NET 10.0.12: `master` 104.7 ns and 1.05 KB; the serializer spike, which has the same routing code, 105.5 ns and 1.05 KB; this branch with no wrapper registered 105.3 ns and 1.05 KB. The difference is within the error of about ±0.5 ns and allocates nothing extra. Choosing the serializer costs nothing measurable when no outgoing serialization is configured: in the spike's benchmark of one send through `SerializeMessageConnector`, the difference to `master` was within the measurement error, and the only extra allocation is the logical endpoint field on each send strategy. With three rules, a send took about 25 to 30 ns longer, about 20 percent of the connector's time.
- **Cost of a wrap.** The copying test wrapper in the same benchmark takes 207.9 ns and 1.81 KB per routing context, 0.76 KB more than without a wrap. The cost is per operation. A native publish creates one multicast operation, so the wrap runs once. A publish to message-driven subscribers creates one unicast operation per subscriber, so the wrap runs once per subscriber. The spike tests only the native case.
- **Message IDs.** The CloudEvents package sets `NServiceBus.MessageId` from the CloudEvent `id` alone, while the specification makes only `source` plus `id` unique; how to handle that is an open package issue. A wrapper that writes `id` from `NServiceBus.MessageId` and a stable `source` round-trips through the current mapping and through a mapping that combines both. Accepted with that constraint on the wrapper.
- **Transports differ, and binary mode depends on the binding.** Structured mode reaches NServiceBus receivers on every transport. Binary mode needs a binding that the transport's header mapping matches:
  - Azure Service Bus writes every header as a string application property and maps `NServiceBus.ContentType` to the native content type. It uses AMQP 1.0, so the CloudEvents AMQP binding applies: CloudEvents 1.0.2 uses the `cloudEvents:` prefix, and the draft adds `cloudEvents_`. Strings are valid values, but a wrapper that returns `Dictionary<string, string>` cannot write native AMQP types such as `timestamp`.
  - RabbitMQ writes headers to the AMQP 0-9-1 header table, and the CloudEvents AMQP binding covers only AMQP 1.0. The [RabbitMQ binding that Knative maintains](https://github.com/knative-extensions/eventing-rabbitmq/blob/main/cloudevents-protocol-spec/spec.md) uses `ce-` headers. It is a draft, listed among the proprietary specifications on the CloudEvents `main` branch.
  - Google Pub/Sub writes each header as an attribute with the same name, which matches the `ce-` attributes of Google's [draft Pub/Sub binding](https://github.com/googleapis/google-cloudevents/blob/main/docs/spec/pubsub.md). A header that exceeds the attribute limits moves into a JSON prefix of the message data, and so does the last attribute when all 100 are in use. Consumers outside NServiceBus then see neither a binary nor a structured CloudEvent unless they read that prefix.
  - Amazon SQS wraps outgoing messages in its own JSON by default; with `DoNotWrapOutgoingMessages` it puts all headers into one JSON message attribute. A binary CloudEvent sent through it reaches NServiceBus receivers, which read the headers back, but not other consumers. The package's acceptance tests send binary CloudEvents through SQS this way. Structured mode reaches other consumers only with `DoNotWrapOutgoingMessages`.
  - The SQL transports and the Learning transport store headers as JSON, and CloudEvents defines no binding for them.

  Accepted for this proposal: structured mode works on every transport, and binary mode waits for an answer to how a wrapper learns the binding (open question 5). A wrapper cannot detect the transport through this seam.
- **Trace context.** Core starts the incoming span after unwrapping, from the unwrapped headers ([#8092](https://github.com/Particular/NServiceBus/pull/8092)). Trace context inside an envelope therefore reaches the span when the envelope handler copies it into the returned headers. The CloudEvents structured handler copies every attribute to a header of the same name, so a `traceparent` attribute from the [distributed tracing extension](https://github.com/cloudevents/spec/blob/v1.0.2/cloudevents/extensions/distributed-tracing.md) becomes the `traceparent` header. The binary handlers keep `ce-traceparent` as it arrived, and Core does not read that header. Mitigation: in structured mode the wrapper writes the distributed tracing extension; in binary mode it also keeps `traceparent` as a transport header. Whether `NServiceBus.TraceParent` travels inside the envelope is left to the wrapper. The spike's test wrapper writes `traceparent` as a body attribute in structured mode, and keeps it as a header with the `keep-traceparent` option. No test checks trace continuation, so the spike does not show that the receiver's span continues the trace.
- **Header leakage.** NServiceBus headers would travel next to a structured CloudEvent. Mitigation: the wrapper removes headers that the format must not carry and keeps the ones the transport and tracing need. The spike's test wrapper returns only `NServiceBus.ContentType`, and `traceparent` when an option asks for it, so it drops every other header. No test checks which headers reach the receiver.
- **Replies follow the incoming serializer only when outgoing serializers are configured.** An endpoint that already reads XML through `AddDeserializer<XmlSerializer>()` and replies with its main JSON serializer would otherwise start replying in XML after an upgrade. Accepted: the same endpoint replies differently before and after it configures its first outgoing serializer, and the documentation for that setting says so. Making it the default for every endpoint is a candidate for a major version.
- **`ReplyToOriginator` does not follow the originator's serializer yet.** Until the saga metadata seam exists, a saga replies to its originator with the main serializer, which may not be the serializer the originator used. Accepted, because it is today's behavior, and `ReplyOptions` can choose the serializer for one reply. Sagas started before a persister adopts the seam have no stored content type and keep using the main serializer.
- **Receivers without the deserializer.** A receiver that has no deserializer for the content type falls back to its main serializer, which fails. The message moves to the error queue without retries, with a `MessageDeserializationException` that does not mention the content type. The sender cannot check this at startup or at send time, because it does not know which deserializers a receiver has. Mitigation: the receiver reports a content type that matches no deserializer, in the exception or a log entry.
- **Receivers without an envelope handler** get `application/cloudevents+json` and use their default serializer, which usually fails. Accepted: the decision is configured per destination, so the sender has to know what the receiver supports.
- **A system where every message is a CloudEvent.** The endpoint default covers every send and publish, so all business messages can be wrapped. Infrastructure messages stay as they are:
  - Audit copies are unwrapped NServiceBus messages. ServiceControl reads them; wrapping them needs ServiceControl changes and is out of scope, as the package requirements say.
  - Error queue copies and delayed retries keep the envelope the message arrived in, because recoverability works on the message as the transport received it.
  - `ForwardCurrentMessageTo` sends the unwrapped incoming message. A consumer behind a forward that reads only CloudEvents cannot read it. Mitigation: an open question.
  - Retry acknowledgements and subscription control messages are read only by ServiceControl and NServiceBus publishers.
  - Saga timeouts and other sends to the endpoint itself are wrapped when the endpoint default says so, and the endpoint unwraps them again. Accepted; a routing rule for the local queue can exclude them.

  A non-NServiceBus consumer that reads every queue of such a system will find NServiceBus messages in the audit queue and behind forwards.
- **The Messaging Bridge and ServiceControl** do not run the Core pipeline and cannot wrap. The bridge forwards what it gets. Accepted, the same as for unwrapping.

## Alternative approaches

### Wrap at the end of the dispatch stage

Run the wrapper per operation just before `IMessageDispatcher.Dispatch`, and store the decision as a string in `DispatchProperties` so that it survives the outbox. This was the first version of this proposal. It keeps the outbox format-agnostic and lets dispatch-stage behaviors see the unwrapped message. It was not chosen because every replay wraps again, so wrappers must produce identical output on every call, the decision travels in `DispatchProperties` and has to be removed before the transport stores it, and the wrapper on a replay sees only stored strings, not the context.

### Wrap at the serialization step

The serialization step knows the message type, the intent, the logical options, and that the operation is a user operation. It was not chosen because the destination is not resolved: `UnicastRoutingStrategy` hides it, and a publish may have several strategies that share one body. This is the strongest alternative if the format turns out to depend only on the operation and message type, never on the destination.

### Wrap in the transport dispatcher

The dispatcher knows the native binding, for example AMQP application properties or SQS message attributes, so it is the only place that could produce a correct binary mode on every transport. It was not chosen because it lacks the intent and purpose of an operation, and every transport would implement every format. The unwrapping decision rejected the same option for the same reasons. It is likely to return for binary content mode, where transport-specific mapping matters most.

### An endpoint-wide switch that wraps everything

Wrap every send and publish with one wrapper, and exclude audit and recoverability. It is the smallest API and needs no decision step. It was not chosen because the requirements ask for per-destination and per-operation configuration, and an endpoint that wraps everything cannot talk to endpoints that do not unwrap. The receive-only decision of the package rejected the same scope for that reason. It is the first configuration level of this design.

### No Core change; a behavior in a downstream package

A package can add a routing-stage or dispatch-stage behavior today and wrap the operations it recognizes. It needs no Core change and can be removed freely. It was not chosen because Core cannot guarantee that the behavior runs after every other behavior in its stage, so another behavior may change headers after wrapping. A routing-stage behavior also sees one shared message for all routing strategies, not one per destination, and a package cannot change the serializer. This option is the right vehicle for a prototype of the wrapper itself.

## Open questions

Ranked by how much each blocks the design, with the smallest prototype that would settle it.

1. **Do audit, delayed retries, move to error, and forwarding really never see a decision?** This is inferred from where their routing contexts are created. `ContextBag.TryGet` reads parent bags, so a decision set on an incoming context instead of the outgoing physical message context would leak. The wrap decision carries the message ID, and `RoutingToDispatchConnector` checks it. No test covers audit, delayed retries, move to error, or forwarding. Prototype: acceptance tests that send a wrapped message from a handler that then fails, is retried, moves to error, and is audited, asserting each dispatched copy.
2. **Does the wrap decision work in `SerializeMessageConnector`?** Partly. The spike (PR #8101) tests sends, publishes, replies, and a mutator that changes the message type, which gets the replacement's rule (`When_wrapping_sends_with_mutated_message_type`). It does not test a nested send from a behavior in the routing stage. Prototype: a nested send from a behavior in the routing stage, in an acceptance test that asserts the wrap of the nested send and of the outer send.
3. **Should `ForwardCurrentMessageTo` be able to wrap?** In a system where every message is a CloudEvent, forwards are the one gap for business messages. Prototype: a forward option that carries a wrap decision, or a forward that rewraps in the incoming format, in an acceptance test with a forwarding endpoint.
4. **What is the cost for endpoints without wrappers?** Answered for the `RoutingToDispatchConnector` lookup by the benchmark in [Consequences](#consequences). Still open: the cost of `SerializeMessageConnector` when wrap rules are configured, which the benchmark did not measure. Prototype: extend the serializer spike's benchmark to a send with a wrap rule through `SerializeMessageConnector`.
5. **How does a wrapper learn the binding for binary mode?** The sender chooses the mode, but the transport's header mapping fixes the binding, and Core does not report it. Three answers are possible:
   - The wrapper's options name the binding. This needs no Core or transport change, but nothing checks the options against the transport, so a wrong binding produces messages that consumers outside NServiceBus cannot read.
   - The transport reports its binding, for example a property on `TransportDefinition`, and Core or the wrapper checks the configured mode at startup. This lets a wrapper throw for a mode that the transport cannot carry, as [Envelope wrappers](../envelope-wrappers.md#order-and-fallback) requires. It needs public Core API and a release of every transport.
   - The transport writes binary mode itself, the alternative in [Wrap in the transport dispatcher](#wrap-in-the-transport-dispatcher).

   On Amazon SQS, binary mode reaches other consumers only with a transport change that writes headers as individual message attributes, within the limit of 10 attributes for each message. Prototype: a `TransportDefinition` property that names the binding, reported by the Learning transport and one broker transport, and a wrapper that rejects binary mode at startup when the transport reports none.
6. **Where does trace context go?** The spike (PR #8101) has no trace test. Its test wrapper writes `traceparent` as an attribute, and an option also keeps it as a header, but no test asserts either. Prototype: an acceptance test with a wrapping sender in each content mode and two receivers, one with the envelope handler and one with a plain CloudEvents consumer, asserting that both continue the trace.
7. **Should the correlation extension carry `NServiceBus.CorrelationId` and `NServiceBus.RelatedTo`?** The draft CloudEvents correlation extension defines `correlationid` and `causationid`. Prototype: map both in the wrapper and the envelope handler, and check a saga correlation round trip.

Settled by the serializer spike in [#8100](https://github.com/Particular/NServiceBus/pull/8100):

- **Can the serializer be chosen per operation, and where?** Yes, in `SerializeMessageConnector`, which has every input the choice needs and sees the message type after mutators changed it. Acceptance tests check the content type on the receiver for destination rules, message type rules, send, publish, and reply options, replies, and native, message-driven, and migration mode publishes. An outbox replay sends the body serialized on the first attempt.
- **How does an operation name a serializer?** By content type, as described in [The serializer](#the-serializer). Two System.Text.Json serializers with different content types work side by side, and a rule can choose the main serializer.
- **Do replies with the incoming serializer break existing behavior?** No existing acceptance test changed its result, because the rule applies only on endpoints that configure outgoing serialization.
- **What does choosing the serializer cost?** See the consequence on endpoints without wrappers.
- **How does the decision step read the send destination?** Through the logical endpoint that `UnicastSendRouter` records on the strategy, as described in [The serializer](#the-serializer).

### Prior art to check

- Wolverine opts into CloudEvents per endpoint, structured mode only, and carries custom headers as lowercase extension attributes.
- Knative correlates replies through extension attributes routed by a broker, not through a reply address.
- The draft CloudEvents correlation extension defines `correlationid` and `causationid`.

These were not verified for this proposal.

## Appendix A: the outgoing path in current Core

These facts were checked against the code on `master`:

- `SerializeMessageConnector` serializes the message once with the single outgoing serializer and sets `NServiceBus.ContentType` and `NServiceBus.EnclosedMessageTypes`. Control messages skip serialization ([code](../../src/NServiceBus.Core/Pipeline/Outgoing/SerializeMessageConnector.cs)). The serializer is chosen at configuration time ([code](../../src/NServiceBus.Core/Serialization/SerializationFeature.cs)).
- `OutgoingPhysicalToRoutingConnector` writes trace context to the headers and creates the `OutgoingMessage`. The body can still change through `OutgoingMessage.UpdateBody` ([code](../../src/NServiceBus.Core/Pipeline/Outgoing/OutgoingPhysicalToRoutingConnector.cs)).
- `AttachSenderRelatedInfoOnMessageBehavior` sets `NServiceBus.TimeSent` and `NServiceBus.Version` in the routing stage, only when missing. It also runs for audit messages ([code](../../src/NServiceBus.Core/Pipeline/Outgoing/AttachSenderRelatedInfoOnMessageBehavior.cs)).
- `RoutingToDispatchConnector` creates one `TransportOperation` per routing strategy. All operations share one body. Headers and `DispatchProperties` are copied only when there is more than one strategy ([code](../../src/NServiceBus.Core/Pipeline/Outgoing/RoutingContextExtensions.cs)). Operations with default consistency go to `PendingTransportOperations`; the others are dispatched immediately ([code](../../src/NServiceBus.Core/Pipeline/Outgoing/RoutingToDispatchConnector.cs)).
- With the outbox enabled, `TransportReceiveToPhysicalMessageConnector` stores each pending operation's message ID, headers, body, and `DispatchProperties`, and replays them for a duplicate through batch dispatch and dispatch ([code](../../src/NServiceBus.Core/Pipeline/Incoming/TransportReceiveToPhysicalMessageConnector.cs)).
- `ImmediateDispatchTerminator` calls `IMessageDispatcher.Dispatch` ([code](../../src/NServiceBus.Core/Pipeline/Outgoing/ImmediateDispatchTerminator.cs)).
- Audit (`RouteToAudit`), delayed retries (`DelayedRetry`), move to error (`MoveToError`), and `ForwardCurrentMessageTo` enter at the routing stage with routing contexts they create themselves. Audit and delayed retries set new `DispatchProperties`; move to error and forwarding set none. Forwarding sends the unwrapped incoming message ([audit](../../src/NServiceBus.Core/Audit/RouteToAudit.cs), [delayed retry](../../src/NServiceBus.Core/Recoverability/DelayedRetry.cs), [error](../../src/NServiceBus.Core/Recoverability/MoveToError.cs), [forward](../../src/NServiceBus.Core/Unicast/IncomingMessageOperations.cs)).
- User operations copy the options' `DispatchProperties` into the send or publish context ([code](../../src/NServiceBus.Core/Unicast/MessageOperations.cs)).
- `UnicastRoutingStrategy` keeps its destination private and exposes it only through `Apply()` ([code](../../src/NServiceBus.Core/Routing/UnicastRoutingStrategy.cs)). The resolved destination appears per operation as the `AddressTag`.
- No envelope handler result tells the pipeline which format a message arrived in ([code](../../src/NServiceBus.Core/Envelopes/IEnvelopeHandler.cs)).
