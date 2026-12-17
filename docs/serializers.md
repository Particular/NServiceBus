# Serializers

A serializer implements `IMessageSerializer` and is created by a `SerializationDefinition`. This page describes when Core calls a serializer and what Core expects from it. For how to implement and register one, see [Custom serializers](https://docs.particular.net/nservicebus/serialization/custom-serializer). For how Core resolves `NServiceBus.EnclosedMessageTypes` into the types it passes to the serializer, see [Enclosed message types](enclosed-message-types.md).

## Creation and lifetime

Core creates the main serializer and each additional deserializer once, when the endpoint starts:

1. It merges the endpoint settings into the settings registered with the serializer and locks them, so that the serializer can read endpoint settings such as `Conventions`. Core's XML serializer does. Store serializer options under keys that only the serializer uses. When endpoint code sets the same key, the endpoint value replaces the serializer's value.
2. It calls `SerializationDefinition.Configure` with those settings.
3. It calls the returned factory once with the endpoint's `IMessageMapper`.

Core keeps that instance for the lifetime of the endpoint and calls it concurrently for different messages, so a serializer must be thread-safe.

`ContentType` must not be empty or whitespace. Endpoint startup fails when it is.

## Choosing a serializer

The main serializer serializes every outgoing message.

For an incoming message, Core uses the additional deserializer whose `ContentType` equals the `NServiceBus.ContentType` header. The comparison is ordinal and case-sensitive. When the header is missing, empty, or matches no additional deserializer, Core uses the main serializer. Endpoint startup fails when two additional deserializers have the same `ContentType`.

Core reads the content type only from the message headers. A message from a native producer has `NServiceBus.ContentType` only when the transport sets it, for example from a native content-type property, as the [Azure Service Bus](https://github.com/Particular/NServiceBus.Transport.AzureServiceBus/blob/6ec6ebd8/src/Transport/Receiving/ServiceBusReceivedMessageExtensions.cs#L46-L49) and [RabbitMQ](https://github.com/Particular/NServiceBus.RabbitMQ/blob/d1c72e84/src/NServiceBus.Transport.RabbitMQ/Receiving/MessageConverter.cs#L80-L83) transports do. Without it, Core uses the main serializer.

Before it calls `Deserialize`, Core sets `NServiceBus.ContentType` to the content type of the serializer it chose, so that later behaviors can read it.

## Serialize

Core calls `Serialize` once for each outgoing message, except when a behavior called `SkipSerialization` on the outgoing logical message context. Core then sends an empty body and sets neither `NServiceBus.ContentType` nor `NServiceBus.EnclosedMessageTypes`. For example, NServiceBus.Callbacks sends an `int` or enum reply as a header and marks it as a control message, so that the receiver does not deserialize it either.

A behavior that skips serialization should also set `NServiceBus.ControlMessage` to `bool.TrueString`, so that a receiver whose serializer supports zero-length messages skips the message instead of failing on it. Other components also treat the message as a control message. For example, ServiceControl classifies it as a system message.

Core sets `NServiceBus.ContentType` to the serializer's `ContentType` and sets `NServiceBus.EnclosedMessageTypes` itself. The serializer writes only the body.

Core passes a `MemoryStream` and reads the body from it after `Serialize` returns. Do not close or dispose the stream. When the serializer writes no bytes, Core sends the message with an empty body. A receiver deserializes it only when its serializer supports zero-length messages, as described in [Empty bodies](#empty-bodies).

An exception from `Serialize` propagates to the code that sent the message. In a message handler, the exception fails the incoming message, and recoverability handles it.

## Deserialize

Core does not call `Deserialize` for:

- Control messages, which have `NServiceBus.ControlMessage` set to `true`. Their data is in the headers.
- Messages with an empty body, unless the chosen serializer supports zero-length messages. Core skips deserialization, and no message handler runs.

For other messages, `messageTypes` contains the types that Core resolved from `NServiceBus.EnclosedMessageTypes`, in header order. It is `null` when the header is missing and empty when no entry resolves. In both cases, the serializer has to infer the type from the body, or throw. Core calls `Deserialize` without resolved types only when message type inference is enabled. Otherwise it throws before calling the serializer.

`body` can be pooled memory. When an envelope handler unwrapped the message, Core returns the buffer to the pool when message processing ends, as described in [The body buffer](envelope-handlers.md#the-body-buffer). The messages that `Deserialize` returns must not reference the memory of `body`.

Core processes each returned object as a separate logical message, in array order. Return one message. Core supports several messages in one body only for legacy messages.

Core wraps any exception from `Deserialize` in a `MessageDeserializationException`. That exception is unrecoverable by default, so the message goes to the error queue without retries.

## Empty bodies

Some formats, such as protobuf, write a message whose fields all have default values as zero bytes. A serializer for such a format returns `true` from `IMessageSerializer.SupportsZeroLengthMessages`. The default implementation returns `false`.

Core reads the property from the serializer it chose for the message, so an additional deserializer can support empty bodies when the main serializer does not. When the chosen serializer supports them, Core treats an empty body like any other body, and the rules in [Deserialize](#deserialize) apply:

- When message type inference is disabled, a message whose type Core cannot resolve fails with `MessageDeserializationException`, so it is not lost without notice.
- When inference is enabled, the serializer receives the empty body with `messageTypes` `null` or empty. It cannot infer a type from zero bytes, so it should throw.
