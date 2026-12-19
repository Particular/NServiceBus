# Serializers

A serializer implements `IMessageSerializer` and is created by a `SerializationDefinition`. This page describes when Core calls a serializer and what Core expects from it. For how to implement and register one, see [Custom serializers](https://docs.particular.net/nservicebus/serialization/custom-serializer). For how Core resolves `NServiceBus.EnclosedMessageTypes` into the types it passes to the serializer, see [Enclosed message types](enclosed-message-types.md).

## Creation and lifetime

Core creates the main serializer, each additional deserializer, and each outgoing serializer once, when the endpoint starts. An outgoing serializer is also an additional deserializer, so Core creates one instance for both roles:

1. It merges the endpoint settings into the settings registered with the serializer and locks them, so that the serializer can read endpoint settings such as `Conventions`. Core's XML serializer does. Store serializer options under keys that only the serializer uses. When endpoint code sets the same key, the endpoint value replaces the serializer's value.
2. It calls `SerializationDefinition.Configure` with those settings.
3. It calls the returned factory once with the endpoint's `IMessageMapper`.

Core keeps that instance for the lifetime of the endpoint and calls it concurrently for different messages, so a serializer must be thread-safe.

`ContentType` must not be empty or whitespace. Endpoint startup fails when it is.

## Choosing a serializer

Rules and `UseSerializer` options name a serializer by its `ContentType`. The name can refer to the main serializer, an additional deserializer, or an outgoing serializer, so a rule can choose the main serializer without creating a second instance. When an additional deserializer has the content type of the main serializer, the name refers to the main serializer. Endpoint startup fails when:

- a rule names a content type that no serializer has;
- two outgoing serializers have the same content type;
- an outgoing serializer has the content type of the main serializer;
- an outgoing serializer has the content type of an additional deserializer. `AddOutgoingSerializer` also adds a deserializer, and a content type has one deserializer. To send with an additional deserializer, name its content type in a rule or option.

Startup cannot check options, so a send, publish, or reply fails when its option names a content type that no serializer has.

When the endpoint configures no outgoing serializer and no outgoing serialization rule, the main serializer serializes every outgoing message that has no `UseSerializer` option.

Core chooses the serializer in `SerializeMessageConnector`, so the choice uses the message type after outgoing message mutators and logical stage behaviors have run. For a send, Core uses the first serializer that applies:

1. The serializer named with `UseSerializer` on the `SendOptions`.
2. The serializer of the rule for the destination. The rule matches the logical endpoint that routing resolved, including routes to this endpoint and to a specific instance. For a send to an explicit address, it matches the address.
3. The serializer of the message type rule for the most derived type among the rules that match the message type.
4. The main serializer.

For a publish, Core uses the serializer named on the `PublishOptions`, then the message type rule, then the main serializer. A publish has one body for all subscribers, so destination rules do not apply to it, even with message-driven publish/subscribe. Core logs a warning once per event type and subscriber when a destination rule matches a subscriber.

For a reply, Core uses the serializer named on the `ReplyOptions`, then the serializer whose content type matches the `NServiceBus.ContentType` header of the message being handled, then the main serializer. Destination and message type rules do not apply to replies.

`ReplyToOriginator` always uses the main serializer. This is an accepted limitation. The originator needs the serializer of the message that started the saga, but the saga does not store that message's content type. The message being handled is usually a later one, so its serializer can differ. When the originator sent with another serializer, it receives the reply in the format of the main serializer and needs a deserializer for it. `ReplyToOriginator` takes no `ReplyOptions`, so no option changes the serializer. Storing the content type with the saga needs a [saga metadata seam](https://github.com/Particular/NServiceBus/issues/8121).

When two message type rules for unrelated types, such as two interfaces, match one message type, neither rule is more specific. Endpoint startup fails when that happens for a message type that the endpoint has registered. For other message types, the first send or publish of that type fails.

Core does not check that a receiver has a deserializer for the content type it sends.

For an incoming message, Core uses the additional deserializer whose `ContentType` equals the `NServiceBus.ContentType` header. The comparison is ordinal and case-sensitive. When the header is missing, empty, or matches no additional deserializer, Core uses the main serializer. Endpoint startup fails when two additional deserializers have the same `ContentType`.

Core reads the content type only from the message headers. A message from a native producer has `NServiceBus.ContentType` only when the transport sets it, for example from a native content-type property, or when an [envelope handler](envelope-handlers.md#the-returned-headers) sets it. Without it, Core uses the main serializer.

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
