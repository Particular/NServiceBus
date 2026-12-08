# Envelope wrappers

> **Proposed contract.** Nothing on this page exists in Core. It describes what Core would guarantee to an envelope wrapper, and expect from one, if [Wrap envelopes in Core at the end of the dispatch stage](decisions/2026-12-08-wrap-envelopes-in-core.md) is accepted. Statements about current Core behavior are marked as such and link to code.

An envelope wrapper would turn an outgoing NServiceBus message into the headers and body of an envelope format, such as a CloudEvent, just before Core hands the operation to the transport's `IMessageDispatcher`. It is the outgoing counterpart of an [envelope handler](envelope-handlers.md).

Wrapping happens in two steps:

1. A **wrap decision** step runs in the outgoing pipeline before serialization. It decides whether an operation is wrapped, by which wrapper, and with which options, and records that decision as a string entry in the operation's `DispatchProperties`.
2. The **wrapper** runs once per transport operation at the end of the dispatch stage, and wraps only operations that carry a decision.

The split exists because each step needs information that the other position lacks. The decision needs the message intent, the message type, the incoming envelope format, and the options of the send, publish, or reply. The wrapper needs the resolved destination, the final headers, and the serialized body, and must also run when the outbox replays stored operations.

## When envelope wrappers run

Core would run the wrapper for every `TransportOperation` that reaches the end of the dispatch stage and carries a wrap decision in its `DispatchProperties`. This covers:

- operations dispatched immediately, through `ImmediateDispatchTerminator` ([code](../src/NServiceBus.Core/Pipeline/Outgoing/ImmediateDispatchTerminator.cs));
- operations batched in `PendingTransportOperations` and dispatched when the handler pipeline completes;
- operations that the outbox replays for a duplicate message. Current Core passes those through the batch dispatch and dispatch stages only ([message dispatchers](message-dispatchers.md#dispatch-paths), [code](../src/NServiceBus.Core/Pipeline/Incoming/TransportReceiveToPhysicalMessageConnector.cs)).

Core would not run wrappers for:

- operations without a wrap decision. In current Core, audit (`RouteToAudit`), delayed retries (`DelayedRetry`) and move to error (`MoveToError`) create their routing contexts from the incoming or failed message and set their own `DispatchProperties` or none. A decision made for a user operation therefore does not reach them. This is inferred from the code and not covered by a test.
- dispatches that bypass the pipeline: satellite recoverability and subscription control messages, which call `IMessageDispatcher.Dispatch` directly.
- components that do not run the Core pipeline, such as the Messaging Bridge and ServiceControl.

A send-only endpoint would run wrappers. Unlike envelope handlers, wrappers do not depend on a receiver.

## Order and fallback

The wrap decision names one wrapper. Core would not try wrappers in turn the way it tries envelope handlers, because a wrapper cannot tell from the message whether it should wrap it.

1. Core looks up the wrapper named in the decision among the registered wrappers.
2. When the decision names a wrapper that is not registered, Core throws. The operation fails instead of reaching the destination in a format the decision did not ask for.
3. When the wrapper throws, the exception fails the dispatch like a transport exception would. Inside message processing, recoverability handles the incoming message. Outside it, the caller of `Send` or `Publish` sees the exception.
4. When the wrapper declines to wrap, for example because the transport binding cannot carry the format, it has to throw. Sending unwrapped would break the receiver's expectation.

Failing instead of falling back is the main difference from envelope handlers. An envelope handler that does not recognize a message leaves it for the regular pipeline. A wrapper that skips a message sends it in a format the destination was configured not to receive.

## Inputs

- The `TransportOperation`: its `OutgoingMessage` (message ID, headers, body), its `AddressTag`, and its `DispatchProperties`. For a unicast operation the `AddressTag` holds the resolved destination; for a multicast operation it holds the event type.
- The wrap decision: the string value that the decision step stored in `DispatchProperties`. Core treats it as opaque, apart from the wrapper name.
- The `ContextBag` of the dispatch context. It is available on the first dispatch and on an outbox replay, but values that the decision step set in an outgoing context are not available on a replay. Anything the wrapper needs must be in the headers or `DispatchProperties` as strings, as [message dispatchers](message-dispatchers.md#delivery-properties) already requires of transports.
- A body writer, see [The body buffer](#the-body-buffer).

The wrapper should not need the logical message instance or its .NET type. On a replay, the outbox has only headers, body, and dispatch properties ([code](../src/NServiceBus.Core/Reliability/Outbox/TransportOperation.cs)). The message type is available as `NServiceBus.EnclosedMessageTypes` ([format](enclosed-message-types.md)).

## The returned headers

- The wrapper returns the headers that the transport sends. Core would replace the operation's headers with them.
- Start from the operation's headers and remove what the format must not carry. In structured CloudEvents, NServiceBus headers would otherwise travel next to the envelope. Which headers to keep is the wrapper's choice, with these constraints:
  - Keep the headers that the transport reads to dispatch, such as `NServiceBus.ContentType` on Azure Service Bus, or set them to the envelope's values.
  - Decide where trace context goes. Core starts the incoming activity from transport headers before it unwraps ([envelope handlers](envelope-handlers.md#when-envelope-handlers-run)), so a receiver keeps the trace only when `traceparent` stays a transport header.
- Wrapping must be deterministic. The outbox stores the unwrapped operation and its decision, so the first dispatch and every replay wrap again. The same input must give the same output. For CloudEvents, `id` comes from `NServiceBus.MessageId` and `time` from `NServiceBus.TimeSent`, never from the clock or a new GUID.
- The message ID of the `OutgoingMessage` stays the same. The transport reads it, and it is the ID that an envelope handler on the receiver should restore.

## The body buffer

Proposed: Core creates one pooled buffer writer per wrapped operation and returns the memory after `IMessageDispatcher.Dispatch` returns. The wrapped body is valid only during dispatch. A transport that keeps the body longer, for example for a background send, has to copy it. Whether any transport keeps the body after `Dispatch` returns is an open question.

Operations that share a body in current Core keep sharing it until they are wrapped: `RoutingToDispatchConnector` creates all operations of one routing context with the same `ReadOnlyMemory<byte>` ([code](../src/NServiceBus.Core/Pipeline/Outgoing/RoutingContextExtensions.cs)). The wrapper writes to its own buffer and does not modify the shared body.

## Envelope wrapper instances

Proposed, mirroring envelope handlers: Core creates each registered wrapper once per endpoint through constructor injection from the root service provider and keeps it for the lifetime of the endpoint. Wrappers must be thread-safe and must not depend on scoped services. Wrapping runs on the dispatch path for every wrapped operation, so it should only format data and avoid I/O.

## What the rest of the endpoint sees

- Outgoing behaviors in every stage, including the dispatch stage, see the unwrapped message. Core runs the wrapper after the last dispatch-stage behavior.
- The outbox stores the unwrapped message and the decision.
- Audit of the incoming message sends what the endpoint received after unwrapping, as it does today. Outgoing messages are not audited by Core.
- Recoverability works on the incoming message and does not wrap. A message that arrived in an envelope reaches the error queue and delayed retries in the envelope it arrived in, as described in [envelope handlers](envelope-handlers.md#what-the-rest-of-the-endpoint-sees).
- `ForwardCurrentMessageTo` sends the unwrapped incoming message, unwrapped. It does not inherit a decision.
- An endpoint that receives a wrapped message without a matching envelope handler processes it as a regular message with the envelope's content type, and usually fails deserialization.
