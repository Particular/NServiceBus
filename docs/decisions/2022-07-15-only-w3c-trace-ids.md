# NServiceBus uses only W3C trace IDs

**Date:** 2022-07-15
**Pull request:** [#6410](https://github.com/Particular/NServiceBus/pull/6410) (implementation); decision recorded in [Platform#301](https://github.com/Particular/Platform/pull/301)
**Related:**

- [2026-09-23 trace parent header and ambient parent](2026-09-23-trace-parent-header-and-ambient-parent.md) defines the headers that carry the ID
- [2026-09-28 trace context is injected only in the outgoing pipeline](2026-09-28-trace-context-injected-only-in-outgoing-pipeline.md) writes the ID
- [2026-10-01 receive-side trace state and baggage propagation](2026-10-01-receive-side-trace-state-and-baggage-propagation.md) applies only with a valid sender context

## Context

`System.Diagnostics.Activity` supports two ID formats: `Hierarchical` (for example `|abc.1.`) and `W3C`. Only W3C is the format of OpenTelemetry. In 2022, `Hierarchical` was the default on .NET Framework. The NServiceBus.OpenTelemetry community package gave some support for the older standards.

Today `NServiceBus.Core` targets only `net10.0`, where the default is W3C. A hierarchical ID occurs only when:

- the application sets `Activity.DefaultIdFormat` or calls `SetIdFormat(ActivityIdFormat.Hierarchical)`; or
- a sender that is not NServiceBus writes a hierarchical value into the trace parent header.

## Decision

NServiceBus supports only W3C IDs. It discards a parent or a header in another format, and starts a new trace.

1. **NServiceBus spans are W3C.** `ActivityFactory` calls `SetIdFormat(ActivityIdFormat.W3C)` before `Start()` on the incoming, recoverability and outgoing spans. The code comment gives the reason: "so an ambient hierarchical activity does not leak its format into the trace headers". Handler spans get the format from the incoming span.
2. **On receive, a non-W3C ID is not a parent.** `TryParseSenderContext` uses `ActivityContext.TryParse`, which accepts only the W3C format. It tries `NServiceBus.TraceParent` first, then `traceparent`. If neither parses, the message has no sender context.

What happens to a hierarchical ID today:

- **Received in the headers:** the span has no sender context. It has no link to the sender. Its parent is `Activity.Current` (a transport SDK span), or there is none and a new trace starts. NServiceBus does not apply the `tracestate` and `baggage` headers of the message.
- **Ambient on send or receive:** the NServiceBus span keeps the hierarchical activity as `Activity.Parent` in the process. But the span gets a new trace ID and an empty parent span ID, so an exporter shows a new root span. Verified on .NET 10.0.201.
- **Ambient on send, with no NServiceBus send span** (no listener on `NServiceBus.Core`, or the sampler drops the span): `OutgoingPhysicalToRoutingConnector` writes `Activity.Current`, so `NServiceBus.TraceParent` gets the hierarchical ID. Before v11, `LegacyContextPropagation` also writes it to `traceparent`, with trace state and baggage. With the `V11BehaviorSwitch` on, `DistributedContextPropagator.Current` writes `traceparent`. The .NET 10 default is the W3C propagator, which writes nothing for a hierarchical activity. The receiver discards the value in both cases.

## Consequences

- An application that uses hierarchical IDs cannot connect its traces through NServiceBus. Accepted in the Platform decision, because the use of the older standards is low. The Platform decision planned documentation that tells users how to set the W3C format. This ADR does not verify that documentation.
- The pipeline stays simple. Only `ActivityContext.TryParse` and `SetIdFormat` handle the format.
- A sender can write a hierarchical value into `NServiceBus.TraceParent`, which is defined to be in `traceparent` format. The receiver then ignores the header. The bytes are wasted. Follow-up: write the NServiceBus header only when `Activity.Current.IdFormat` is W3C.

## Alternative approaches

The point of leverage is compatibility with the older standards on the send side, the receive side, or both.

### Support the older standards on send and receive

Rejected in the Platform decision for the first release. The adoption of the older standards is very low. The support can be added later if they turn out to be more widely used. On `net10.0` that is now less likely.

### Keep the format of the ambient activity

Do not force W3C, and let a span inherit the format of `Activity.Current`. Not recorded as considered. Under an ambient hierarchical activity, the NServiceBus send span would then also be hierarchical. The receiver could not parse its ID, so the receiver would lose the send span as parent or link. Forcing W3C keeps at least the relation from the send span onward.
