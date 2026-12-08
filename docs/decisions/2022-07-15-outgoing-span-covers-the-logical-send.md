# The outgoing span covers the logical send, not the dispatch

**Date:** 2022-07-15
**Pull request:** [#6410](https://github.com/Particular/NServiceBus/pull/6410) (implementation), [#7846](https://github.com/Particular/NServiceBus/pull/7846) (dispatching events); decision recorded in [Platform#301](https://github.com/Particular/Platform/pull/301)
**Related:**

- [2026-11-17 traces follow the physical flow](2026-11-17-traces-follow-the-physical-flow.md) makes the send span a link on receive
- [2026-09-28 trace context is injected only in the outgoing pipeline](2026-09-28-trace-context-injected-only-in-outgoing-pipeline.md) writes the send span into the headers
- [2026-10-02 single switch for the v11 behaviors](2026-10-02-single-switch-for-v11-opentelemetry-behaviors.md) removes the dispatching events
- [2022-07-15 message headers become span tags](2022-07-15-message-headers-become-span-tags-through-an-allow-list.md) sets the tags at the end of the span

## Context

The outgoing pipeline ends in different ways:

- **Send through `IMessageSession`:** the pipeline runs to the dispatcher and calls the transport.
- **Send from a handler:** the pipeline stops at the routing stage. The operations wait in `PendingTransportOperations`. A batched dispatch runs after the handlers, before control returns to the pump.
- **Send from a handler with immediate dispatch:** the pipeline calls the transport directly.
- **Send from a handler with the outbox:** the operations are stored in the outbox and dispatched after the commit. A duplicate message dispatches the stored operations again.

The transport call is therefore not always inside the send operation. It is hard to connect the transport and SDK operations to the send operation in a meaningful way.

## Decision

The outgoing span covers only the logical operation: the run of the outgoing pipeline. NServiceBus has no span for the batched dispatch.

On this branch:

1. `MessageOperations` starts the span with `ActivityFactory.StartOutgoingPipelineActivity` for send, reply, publish, subscribe and unsubscribe. The span is a `using` variable, so it stops when the pipeline returns or throws.
2. `OutgoingPhysicalToRoutingConnector` writes the span into the trace context headers. `RoutingToDispatchConnector` adds the tags and, with the `V11BehaviorSwitch` on, the destination to the name.
3. With batched dispatch, `RoutingToDispatchConnector` adds the operations to `PendingTransportOperations` and returns. The span stops. `TransportReceiveToPhysicalMessageConnector` dispatches later, under the incoming span.
4. With immediate dispatch, or outside a handler, the dispatch stage runs inside the span.
5. Before v11, the incoming span gets a `Start dispatching` event (with `message-count`) and a `Finished dispatching` event around the batched dispatch. With the `V11BehaviorSwitch` on, these events are not written. Issue [#7689](https://github.com/Particular/NServiceBus/issues/7689) reports that backends that charge per record bill each event, with little diagnostic value.

This agrees with the ADR of 2026-11-17. That ADR states that the send is not the dispatch. The send span is work that ran: the pipeline in the handler. The dispatch is physical work, and the transport SDK spans show it. In v11 the receiver links to the send span instead of using it as parent.

## Consequences

- The duration of a send span is not comparable across paths. With batched dispatch, it excludes the broker call. With immediate dispatch or a session send, it includes it. Accepted by the Platform decision through the alternatives below. The SDK spans show the broker time.
- A failed batched dispatch is recorded on the incoming span, not on the send span. Before v11, the send span already has status `Ok` (`LegacyStatus.SetOk`). With the `V11BehaviorSwitch` on, the status stays unset. Not discussed in the Platform text or the pull requests. The error is visible on the incoming span.
- SDK send spans of a batched dispatch are children of the incoming span, not of the NServiceBus send span. Core does not link them. The relation to the send is only on the receiver side, through the headers. The Platform decision said that transport instrumentation is needed to connect them. This ADR does not verify any transport.
- With the outbox, a duplicate message dispatches stored operations again. Their headers point to send spans in an earlier attempt. The new incoming span gets `nservicebus.outbox.deduplicated_message` (v11 name).
- With the `V11BehaviorSwitch` on, the batched dispatch has no NServiceBus signal on the span. Mitigation: subscribe to the transport SDK spans.

## Alternative approaches

The point of leverage is a span for the dispatch. It returns with the physical-flow rule of 2026-11-17.

### A dedicated span for the batched dispatch

Rejected in the Platform decision. Batched and immediate dispatches would look different, which can confuse. The logical flow would be harder to follow and would need more links. The user experience would focus on technical details.

### Keep the send span open until the dispatch

Rejected in the Platform decision. With several sends from one or more handlers, the span lengths would vary a lot. Each span would include the time of the sends after it, until the dispatch. The benefit is small.
