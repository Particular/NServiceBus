# Message headers become span tags through an allow list

**Date:** 2022-07-15
**Pull request:** [#6410](https://github.com/Particular/NServiceBus/pull/6410) (header mapping), [#7959](https://github.com/Particular/NServiceBus/pull/7959) (array form of the enclosed message types); decision recorded in [Platform#301](https://github.com/Particular/Platform/pull/301)
**Related:**

- [2026-10-21 no messaging semantic convention attributes](2026-10-21-no-messaging-semantic-convention-attributes.md) gives the `nservicebus.*` names of the tags
- [2026-06-10 no message payloads on spans](2026-06-10-no-message-payloads-on-spans.md) keeps the body and the message properties out of the tags
- [2025-10-01 unwrap envelopes in Core](2025-10-01-unwrap-envelopes-in-core-before-the-incoming-pipeline.md) runs after the incoming tags are set
- [2026-10-02 single switch for the v11 behaviors](2026-10-02-single-switch-for-v11-opentelemetry-behaviors.md) controls the array form

## Context

Tags (attributes) on a span let a user search, filter and analyze traces. Useful values, such as the saga ID, the message intent or the conversation ID, are set by many behaviors along the pipeline. Most of these values are already in the message headers.

To add each value at the behavior that sets it, NServiceBus must instrument many behaviors. Each new behavior must then remember to add its tag.

Constraints:

- A header can be set late in the pipeline. The span must get its tags before the pipeline loses the message.
- With batched dispatch, the outgoing pipeline ends before the dispatch ([2022-07-15 outgoing span](2022-07-15-outgoing-span-covers-the-logical-send.md)).
- Tag names use the `nservicebus.*` namespace (ADR of 2026-10-21).
- Message content does not go on spans (ADR of 2026-06-10). A header can also carry any value that the user puts in.

## Decision

1. **NServiceBus copies message headers to span tags, on incoming and outgoing spans.** It does not instrument each behavior.
2. **An allow list selects the headers.** `ActivityDecorator.HeaderMapping` maps 32 NServiceBus headers to tag names in `ActivityTags`, for example `NServiceBus.MessageId` to `nservicebus.message_id`. Other headers, including user headers, are not copied. The list is internal. There is no API to extend it.
3. **Outgoing: at the latest point before batched dispatch.** `RoutingToDispatchConnector` copies the headers of the outgoing message to the outgoing span.
4. **Incoming: when the span is created.** `ActivityFactory.StartActivityFromIncomingMessage` copies the headers before `Start()`. This applies to the incoming span and to the recoverability span.
5. **Only when the listener reads the data.** The copy runs only when `Activity.IsAllDataRequested` is true. On the outgoing side, `TryGetOutgoingPipelineActivity` does this check.
6. **Values that are not in a header are set explicitly**, for example `nservicebus.native_message_id`.
7. **The tag value is the header value as a string.** In v11, `nservicebus.enclosed_message_types` is a string array, split on `;` (#7959). The OpenTelemetry naming rules ask for an array when an attribute holds several values. Before v11 it is the delimited string, unless the `V11BehaviorSwitch` is on.

## Consequences

- A header added after the copy point is not a tag. Examples on this branch:
  - On receive, `InferredMessageTypeEnricherBehavior` adds `NServiceBus.EnclosedMessageTypes` when it is missing. The incoming span of such a message has no `nservicebus.enclosed_message_types` tag.
  - On receive, `MainPipelineExecutor` starts the span before it unwraps an envelope. The tags come from the envelope headers, not from the unwrapped headers.
  - On send, a header that the transport changes at dispatch is not on the span.

  Accepted in the Platform decision. Mitigation: set an explicit tag where the value becomes known, as for the native message ID.
- The set of tags differs per message. It depends on the endpoint configuration, the message and the runtime path. Accepted. The allow list limits the set to at most 32 header tags.
- Each copy reads every header once and does a dictionary lookup. A span that the listener does not record in full (`IsAllDataRequested` is false) skips the copy.
- An array tag is visible only through `Activity.TagObjects`, not `Activity.Tags`. Exporters read `TagObjects` (#7959). A consumer that reads `Activity.Tags` does not see the v11 form.
- A user who needs a custom header as a tag writes a pipeline behavior. The same advice applies to payload data (ADR of 2026-06-10).
- A new entry in the allow list adds a tag. A changed tag name or value form is a telemetry change and follows the v11 switch.

## Alternative approaches

The point of leverage is who chooses the headers: a fixed list in Core, a naming convention, or the user.

### A naming convention, such as all headers that start with `NServiceBus.`

Rejected in the Platform decision. The result is less predictable, the benefit is small, and the header names need a runtime mapping to tag names. A convention also copies internal headers, such as the trace context headers, and any user header that uses the prefix.

### No header copy: each behavior sets its own tags

Rejected in the Platform decision. Every behavior that sets a useful header needs its own instrumentation.

### A public API to add headers to the list

Not recorded as considered. It is credible because user headers carry business keys. A behavior gives the same result today, without new public API.
