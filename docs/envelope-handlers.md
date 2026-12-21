# Envelope handlers

An `IEnvelopeHandler` turns a message that arrives in an envelope format into the headers and body that the incoming pipeline reads. This page describes what Core guarantees to a handler and what it expects from one. For registration and an example, see [Envelope handlers](https://docs.particular.net/nservicebus/messaging/envelope-handlers). [Unwrap envelopes in Core before the incoming pipeline](decisions/2025-10-01-unwrap-envelopes-in-core-before-the-incoming-pipeline.md) records why unwrapping runs in Core.

## When envelope handlers run

Core runs the envelope handlers for every message that the main receiver and the instance-specific receiver hand over, after the transport calls `OnMessage` and before the incoming pipeline starts. Satellite receivers do not run them. A send-only endpoint creates no envelope handlers.

Every retry calls `OnMessage` again and unwraps the message again. A message retried from ServiceControl carries `ServiceControl.Retry.UniqueMessageId` and `ServiceControl.Retry.AcknowledgementQueue` in its transport headers. Core reads them from the returned headers to acknowledge the retry, so an envelope handler that drops them leaves the message marked as failed in ServiceControl. See [The returned headers](#the-returned-headers).

Core starts the incoming pipeline activity after it runs the envelope handlers, from the unwrapped headers. Trace context that an envelope handler copies into the returned headers, such as `NServiceBus.TraceParent`, `traceparent`, `tracestate`, or baggage, becomes the context of the activity. Tags that Core promotes from NServiceBus headers, such as `nservicebus.message_id`, also come from the unwrapped headers. The time spent in the envelope handlers is not part of the activity, and a span that an envelope handler starts is not a child of it.

## Order and fallback

1. Core calls the envelope handlers in the order the features registered them. Registering the same envelope handler type twice keeps the first registration.
2. The first envelope handler that returns a headers dictionary wins. Core does not call the envelope handlers after it.
3. When an envelope handler returns `null`, Core tries the next envelope handler.
4. When an envelope handler throws, Core logs a warning with the exception and tries the next envelope handler. The exception does not fail the message.
5. When no envelope handler returns headers, Core processes the message as the transport received it: the transport headers, body, and native message ID.

An envelope handler should return `null` when it cannot unwrap a message, including a message in its format that is invalid. If it throws, Core logs a warning and tries the next envelope handler, and the exception does not fail the message by itself. Either way the message continues as a regular NServiceBus message, which usually fails deserialization. `MessageDeserializationException` is unrecoverable by default, so the message then goes to the error queue without retries.

## Inputs

- `nativeMessageId`: the native message ID from the transport. Core keeps it as the incoming message's native ID whether or not an envelope handler unwraps the message.
- `incomingHeaders`: the transport's header dictionary. Core passes the same instance to every envelope handler and uses it as the message headers when no envelope handler unwraps the message. Do not modify it. It contains only what the transport maps from the native message. A native property that the transport does not map is not available through `incomingHeaders`. For example, some transports map a native content type to `NServiceBus.ContentType`, and others have no native content type to map.
- `incomingBody`: the body as the transport received it. The span is valid only during the call.
- `extensions`: the `ContextBag` that the transport passed in `MessageContext`. The pipeline contexts for the message are children of this bag, so behaviors can read a value that an envelope handler sets in it.
- `bodyWriter`: see [The body buffer](#the-body-buffer).

## The returned headers

- Return a new dictionary for each call. Core uses the dictionary as the incoming message's headers without copying it, and adds to it. For example, Core adds `NServiceBus.MessageId` when it is missing and sets `NServiceBus.ContentType` during deserialization.
- The returned headers replace the transport headers. Start from a copy of the transport headers, then set the headers taken from the envelope, overwriting transport headers with the same name. Core and ServiceControl add headers to the transport headers that the pipeline reads, such as the headers on a message retried from ServiceControl.
- Set `NServiceBus.MessageId`. When it is missing or empty, Core uses the native message ID. The pipeline, the outbox, and audit all use this ID.
- Set `NServiceBus.EnclosedMessageTypes`. [The NServiceBus.EnclosedMessageTypes header](enclosed-message-types.md) describes the format and how Core resolves it.
- Set `NServiceBus.ContentType` when the body is not in the format of the endpoint's default serializer, so that Core selects the matching deserializer.

Core keeps the transport's `ReceiveProperties` on the unwrapped message.

## Recognizing messages that NServiceBus sent

An envelope handler that recognizes its format from the body alone also sees the regular NServiceBus messages that the endpoint receives, such as its own `SendLocal` messages, replies, events, saga timeouts, and delayed retries. Use `NServiceBus.MessageIntent` to tell them apart:

- Core sets `NServiceBus.MessageIntent` on every message it sends, publishes, or replies with, including delayed messages such as saga timeouts, and on the subscribe and unsubscribe messages it sends. Delayed retries and error queue copies keep the header of the message they copy and do not add it, so a message from a native producer still has no intent after Core retries it.
- Compare the value with the names of the `MessageIntent` values, such as `Send` and `Publish`, so that a header a transport set without an intent does not mark a message as NServiceBus traffic. The Azure Storage Queues transport, for example, sets the header to `0` for a message whose envelope carries no intent.
- Do not use `NServiceBus.Version`. Core adds it, when it is missing, to the delayed retries and error queue copies it dispatches, so a message from a native producer has it after its first retry.
- Do not use `NServiceBus.EnclosedMessageTypes`, because [transports can set it for messages from native producers](enclosed-message-types.md#who-writes-the-header).

A producer outside NServiceBus can still set `NServiceBus.MessageIntent`, for example when it forwards NServiceBus headers.

## The body buffer

The envelope handler writes the unwrapped body to `bodyWriter`. Core creates one writer per message and shares it among the envelope handlers:

- The writer rents memory from `ArrayPool<byte>.Shared` the first time an envelope handler writes to it. A message that no envelope handler writes to rents nothing.
- Core clears the writer before it calls the next envelope handler, so data from an envelope handler that returned `null` or threw does not reach the next one.
- Core returns the memory to the pool when message processing ends: after the incoming pipeline and the `ReceivePipelineCompleted` notification complete, or when the pipeline throws. The unwrapped `IncomingMessage.Body` is valid only until then. Code that keeps the body longer, such as background work started from a message handler, has to copy it.
- When a handler returns headers without writing a body, the message has an empty body. When the serializer that Core selects for the message sets `IMessageSerializer.SupportsZeroLengthMessages`, Core deserializes the empty body like any other body. Otherwise, Core skips deserialization and no message handler runs.

## Envelope handler instances

Core creates each registered envelope handler once per endpoint, when the endpoint starts its receivers, and keeps it for the lifetime of the endpoint. It creates the envelope handler through constructor injection from the endpoint's service provider, not from the message scope, so do not depend on scoped services.

The main and instance-specific receivers share the same instance and call it concurrently for different messages. An envelope handler must be thread-safe.

`UnwrapEnvelope` is synchronous and receives no cancellation token. It runs on the receive path for every message, so keep it to parsing and avoid I/O.

## What the rest of the endpoint sees

- The incoming pipeline, message handlers, sagas, and the outbox see only the unwrapped message.
- Audit sends the unwrapped headers and body. If a behavior replaced the body with `UpdateMessage`, audit sends the unwrapped body from before that change.
- Recoverability works on the message as the transport received it. The transport builds the `ErrorContext` from the native message, so delayed retries and the error queue copy carry the envelope with the recoverability headers added. See [Recoverability](recoverability.md).
- Recoverability reads the message ID from the transport headers: `NServiceBus.MessageId` when present, otherwise the native message ID. When the envelope carries its ID only inside the envelope, recoverability log entries, `MessageFaulted` notifications, and the error queue copy use a different ID than the pipeline. An exception from the pipeline carries the unwrapped ID in `Exception.Data["Message ID"]` and, when it differs, the native ID in `Exception.Data["Transport message ID"]`.
- A custom recoverability policy sees the transport headers, not the unwrapped headers. For example, `NServiceBus.EnclosedMessageTypes` is missing when only the envelope handler set it.
- Components that do not run the Core incoming pipeline, such as the Messaging Bridge and ServiceControl, do not run envelope handlers.
