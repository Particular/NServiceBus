# Envelope wrappers

> **Proposed contract.** Nothing on this page exists in Core. It describes what Core would guarantee to an envelope wrapper, and expect from one, if [Wrap envelopes in Core for sends and publishes](decisions/2026-12-08-wrap-envelopes-in-core.md) is accepted. Statements about current Core behavior link to code.

An envelope wrapper would turn an outgoing NServiceBus message into the headers and body of an envelope format, such as a CloudEvent, when Core creates the transport operation for it. It is the outgoing counterpart of an [envelope handler](envelope-handlers.md).

Wrapping happens in two steps:

1. `SerializeMessageConnector` makes a **wrap decision** when it chooses the serializer. It decides whether a send, publish, or reply is wrapped, by which wrapper, and with which options, and stores the decision with the message ID in the `ContextBag` of the outgoing physical message context.
2. The **wrapper** runs once per transport operation in `RoutingToDispatchConnector`, after the destination is resolved and before the operation is dispatched or added to the batch that the outbox stores.

The decision needs the message intent, the message type, the incoming envelope format, and the options of the operation. The wrapper needs the resolved destination, the final headers, and the serialized body.

## When envelope wrappers run

Core would run the wrapper for every `TransportOperation` that `RoutingToDispatchConnector` creates while the context chain holds a wrap decision. This covers operations dispatched immediately and operations added to `PendingTransportOperations` ([code](../src/NServiceBus.Core/Pipeline/Outgoing/RoutingToDispatchConnector.cs)). Core would compare the message ID of the decision with the message ID of the operation before it wraps. Routing contexts read the decision through their parent `ContextBag` chain, so without this check a decision made for one message would reach the operations of another message in the same chain.

Core would not run wrappers for:

- operations replayed by the outbox. The outbox stores the wrapped message, and a replay dispatches it as stored ([code](../src/NServiceBus.Core/Pipeline/Incoming/TransportReceiveToPhysicalMessageConnector.cs)).
- operations whose routing context is not a child of a send, publish, or reply context. In current Core, audit (`RouteToAudit`), delayed retries (`DelayedRetry`), move to error (`MoveToError`), and `ForwardCurrentMessageTo` create their own routing contexts, so a decision made for a user operation does not reach them. This is inferred from the code and not covered by a test.
- dispatches that bypass the pipeline: satellite recoverability and subscription control messages, which call `IMessageDispatcher.Dispatch` directly.
- components that do not run the Core pipeline, such as the Messaging Bridge and ServiceControl.

A send-only endpoint would run wrappers. Unlike envelope handlers, wrappers do not depend on a receiver.

## Order and fallback

The wrap decision names one wrapper. Core would not try wrappers in turn the way it tries envelope handlers, because a wrapper cannot tell from the message whether it should wrap it.

1. Core looks up the wrapper named in the decision among the registered wrappers.
2. When the decision names a wrapper that is not registered, Core throws at send time. Startup does not check the names. `WrapByDefault<T>()` accepts a wrapper type that is not added with `AddEnvelopeWrapper<T>()`, and the endpoint still starts.
3. When the wrapper throws, the exception propagates like an exception from serialization. Inside message processing, recoverability handles the incoming message. Outside it, the caller of `Send` or `Publish` sees the exception.
4. A wrapper that cannot wrap a message, for example because the transport binding cannot carry the format, throws. Sending the message unwrapped would break the receiver's expectation. Structured mode is the default and works on every transport. Binary mode is available only on a transport that supports it, and the transport decides its binding, so the options cannot name one. Core does not tell the wrapper whether the transport supports binary mode; see open question 5 in [Wrap envelopes in Core for sends and publishes](decisions/2026-12-08-wrap-envelopes-in-core.md#open-questions).

Replies would follow their own rule. Core would take the format of a `Reply` from the reply options, and then from the format that the envelope handler recorded for the incoming message. The endpoint default would not apply to `Reply`, so a reply to a message that arrived without an envelope would not be wrapped unless its options name a format. `ReplyToOriginator` would take the format from the reply options, and then from the endpoint default (`WrapByDefault`), because the saga does not store the format of the message that started it. See [Reply in the envelope format of the incoming message](decisions/2026-12-10-reply-in-the-incoming-envelope-format.md).

An endpoint that registers wrappers but no serializer rules would still choose a format for each operation. Its replies would use the main serializer, and the recorded format would still apply to them.

## Inputs

Core would call the wrapper with this signature:

```csharp
WrappedEnvelope WrapEnvelope(TransportOperation operation, string options, ContextBag extensions)
```

The method is synchronous. It returns a `WrappedEnvelope`, a readonly record struct with a `Dictionary<string, string>` of headers and a `ReadOnlyMemory<byte>` body.

- `operation`: the `TransportOperation`, with its `OutgoingMessage` (message ID, headers, body), its `AddressTag`, and its `DispatchProperties`. For a unicast operation the `AddressTag` holds the resolved destination; for a multicast operation it holds the event type.
- `options`: the options of the wrap decision, without the wrapper name. The wrapper name selects the wrapper and is not passed on.
- `extensions`: the `ContextBag` of the routing context, including its parent chain.

The message type is available as `NServiceBus.EnclosedMessageTypes` ([format](enclosed-message-types.md)).

## The returned headers

- The wrapper returns the headers that the transport sends. Core replaces the operation's headers with them.
- Start from the operation's headers and remove what the format must not carry. In structured CloudEvents, NServiceBus headers would otherwise travel next to the envelope. Keep `NServiceBus.ReplyToAddress`, either as a returned header or inside the envelope. If the receiver does not get it, `Reply` fails with "No `ReplyToAddress` found". The spike (PR #8101) writes it as a `replyto` attribute that its envelope handler restores. Keep the headers that the transport reads to dispatch, such as `NServiceBus.ContentType` on Azure Service Bus, or set them to the envelope's values.
- Write trace context where the receiver reads it. Core starts the incoming span after unwrapping, from the headers that the envelope handler returns ([envelope handlers](envelope-handlers.md#when-envelope-handlers-run)). In structured mode, write the CloudEvents distributed tracing extension, which the package's structured handler copies to a `traceparent` header. In binary mode, also keep `traceparent` as a transport header, because the binary handlers keep `ce-traceparent` as it arrived.
- Write the envelope's ID from `NServiceBus.MessageId`, so that a receiver that maps the ID back to `NServiceBus.MessageId` detects duplicates.
- The message ID of the `OutgoingMessage` stays the same.

## The body

The wrapper returns a new body. Core stores it in the operation, and the outbox stores it with the operation, so it lives until the batch is dispatched or longer. Core does not rent it from a pool.

Operations that share a body in current Core keep sharing it until they are wrapped: `RoutingToDispatchConnector` creates all operations of one routing context with the same `ReadOnlyMemory<byte>` ([code](../src/NServiceBus.Core/Pipeline/Outgoing/RoutingContextExtensions.cs)). The wrapper runs once per operation and returns a new body each time, so a routing context with several routing strategies produces one body per operation. The wrapper does not modify the shared body.

## Envelope wrapper instances

Core would create the registered wrappers on the first wrap, through constructor injection from the root service provider, and keep them for the lifetime of the endpoint. Core would create all of them at that first wrap, not at startup, so a constructor failure in any wrapper fails the first send that wraps. A failed creation would be tried again on the next wrap. Wrappers must be thread-safe and must not depend on scoped services. Wrapping runs on the send path for every wrapped operation, so it should only format data and avoid I/O.

## What the rest of the endpoint sees

- Behaviors in the routing stage and earlier see the unwrapped message. Behaviors in the batch dispatch and dispatch stages see the wrapped message.
- The outbox stores the wrapped message.
- Audit of the incoming message sends what the endpoint received after unwrapping, as it does today.
- Recoverability works on the incoming message and does not wrap. A message that arrived in an envelope reaches the error queue and delayed retries in the envelope it arrived in, as described in [envelope handlers](envelope-handlers.md#what-the-rest-of-the-endpoint-sees).
- `ForwardCurrentMessageTo` sends the unwrapped incoming message, unwrapped.
- An endpoint that receives a wrapped message without a matching envelope handler processes it as a regular message with the envelope's content type, and usually fails deserialization.
