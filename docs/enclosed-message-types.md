# The NServiceBus.EnclosedMessageTypes header

`NServiceBus.EnclosedMessageTypes` tells a receiving endpoint which type to deserialize the body into, and through that type, which message handlers to invoke. This page describes the format Core writes and how Core resolves the header, for [envelope handlers](envelope-handlers.md) and native integrations that set it on messages that NServiceBus did not send. For the user-facing description, see [Message type detection](https://docs.particular.net/nservicebus/messaging/message-type-detection).

## What Core writes

When Core serializes an outgoing message, it sets the header to the assembly-qualified name of the message type, followed by the assembly-qualified names of the base types and interfaces of that type that are message types. The names are separated by `;` with no spaces, the message type comes first, and each name appears once:

```text
MyMessages.OrderPlaced, MyMessages, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null;MyMessages.IOrderEvent, MyMessages, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null
```

`MessageMetadata` builds the value once per message type, and `SerializeMessageConnector` writes it.

## Who writes the header

Core writes the header on every message it serializes, as described above. Native producers and envelope handlers can set it as well. Transports can also set it for a message from a native producer, from native metadata such as a message type property, so that Core knows which type to deserialize the body into. The presence of the header therefore does not show that NServiceBus sent the message.

## How Core reads the header

`DeserializeMessageConnector` reads the header for every incoming message that is not a control message. It skips a message with an empty body unless the deserializer selected by `NServiceBus.ContentType` sets `IMessageSerializer.SupportsZeroLengthMessages`. For the messages it does not skip:

1. It splits the value on `;` and trims each entry.
2. It skips empty entries, which a leading, trailing, or doubled `;` produces, and entries that contain `__impl`, which NServiceBus 3 wrote for generated proxy types.
3. It resolves each remaining entry as described in [How Core resolves an entry](#how-core-resolves-an-entry) and drops entries that do not resolve.
4. It caches the resolved list for each distinct header value for the lifetime of the endpoint. The cache has no size limit, so keep per-message data out of the header.
5. It passes the resolved types, in header order, to the deserializer selected by `NServiceBus.ContentType`.

When the header is missing or no entry resolves, which includes a header that has only empty entries, Core throws if message type inference is disabled. Otherwise Core logs a warning when no entry resolves, except for published events, and the deserializer has to infer the type from the body. Core's System.Text.Json serializer cannot infer it and throws. Either failure becomes a `MessageDeserializationException`, which is unrecoverable by default, so the message goes to the error queue without retries.

## How Core resolves an entry

`MessageMetadataRegistry.GetMessageMetadata(string)` resolves an entry in this order, and caches the result for each entry, including entries that do not resolve:

1. An entry that equals the assembly-qualified name of a registered message type resolves to that type.
2. Core loads the type by name with `Type.GetType`, but only when dynamic type loading is enabled and strict registered-only mode is off. Dynamic type loading is enabled unless `DisableDynamicTypeLoading()` is called. Strict registered-only mode is on when [reflection-based features](trimming-and-aot.md#reflection-based-features) are disabled, which the NServiceBus build targets do for trimmed and Native AOT publishing. A loaded type resolves only if it matches the message conventions. Core then registers it together with its hierarchy.
3. When Core does not load the type by name, or loading finds no type, Core removes the assembly part and compares the full name with the full names of registered message types. A registered type with the same full name matches, even when it is in a different assembly or version.

Step 2 makes a second attempt before step 3. When `Type.GetType` finds no type for the exact name, Core repeats the lookup with the version removed from every assembly name in the entry, including the assembly names of generic type arguments. The simple name and culture of each assembly still have to match. An entry from a sender with a newer contracts assembly therefore resolves to the type in the receiver's assembly. When the exact lookup throws instead, Core logs a warning and continues with step 3.

Writers can rely on these results:

- With dynamic type loading enabled and strict mode off, an assembly-qualified name resolves when the assembly can be loaded and the type matches the message conventions, even if nothing registered the type.
- With dynamic type loading disabled, or in strict registered-only mode, only registered types resolve. A message type is registered when the endpoint has a message handler for it, when assembly scanning finds it, or when code registers it with `AddMessageType<TMessage>()` or `MessageMetadataRegistry.RegisterMessageTypeWithHierarchy`. In strict registered-only mode, the registration must include the hierarchy, which `MessageMetadataRegistry.RegisterMessageTypeWithHierarchy`, generated handler registrations, and `AddMessageType<TMessage>()` calls that the NServiceBus source generator intercepts provide.
- A full name without an assembly part resolves only to a registered type. `Type.GetType` searches only Core and the core library for a name without an assembly.

## Contract versions without assembly scanning

Registering a handler for `IOrderShipped` registers the interface, not every class that implements it. This applies to manual and source-generated handler registration.

Suppose a publisher sends `OrderShipped` from version 1.1 of a contracts assembly. The subscriber has version 1.0 and handles `IOrderShipped`. If .NET cannot load version 1.1, the full name fallback finds `OrderShipped` only if the registry already contains it. Loading version 1.0 of the assembly does not register its types.

The order of incoming messages matters. A successful dynamic lookup can register `OrderShipped` before a newer version arrives. Conversely, the registry caches a failed lookup under the original header entry. Registering the type later under a different assembly-qualified name does not clear that miss.

For [independent deployments](https://docs.particular.net/nservicebus/messaging/sharing-contracts#versioning), keep the assembly version stable as the package version changes. Starting in 10.3, the subscriber can call `AddMessageType<OrderShipped>()` before startup so resolution does not depend on which message arrives first.

## Base types and interfaces

Core finds message handlers from the deserialized type and invokes every handler whose message type is assignable from it. A writer only needs the concrete type in the header when the receiver can resolve and deserialize it. Include base types or interfaces that receivers can deserialize as fallbacks when those receivers do not know the concrete type.

Put the concrete type first, and add other types only from its hierarchy. Core's System.Text.Json serializer deserializes the body into the first type, skips each later type that the current type derives from or implements, and deserializes the body again into any other type as a separate message.
