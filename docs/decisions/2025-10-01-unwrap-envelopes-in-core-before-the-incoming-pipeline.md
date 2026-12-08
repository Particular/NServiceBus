# Unwrap envelopes in Core before the incoming pipeline

## Context

Systems other than NServiceBus can put messages on an endpoint's input queue in an envelope format, such as a CloudEvent. The envelope holds the message ID, the event type, and the payload in fields that NServiceBus does not read. The incoming pipeline reads headers such as `NServiceBus.MessageId` and `NServiceBus.EnclosedMessageTypes`, and a body that the configured serializer can deserialize. Before the endpoint can process such a message, something has to turn the envelope into those headers and that body.

The design had to meet these constraints:

- Endpoints that register no envelope handlers must not pay for unwrapping on the receive path.
- One implementation of an envelope format must work on every transport that can carry the format.
- Pipeline behaviors expect the message ID to be known from the start of the incoming pipeline, and expect the incoming message not to be replaced while the pipeline runs. `ITransportReceiveContext.Message` and `IncomingMessage.MessageId` are read-only, and the outbox reads the message ID for deduplication in the first stage connector.
- Envelope support must be removable without a breaking change. A package that implements a format can be deprecated while Core stays as it is.

## Decision

Core exposes the public `IEnvelopeHandler` interface and the `AddEnvelopeHandler<T>()` extension, which a feature calls to register a handler. Core runs the registered handlers after the transport hands a message to Core and before the incoming pipeline starts. The first handler that unwraps the message produces the headers and body that enter the pipeline. When no handler unwraps it, the message enters the pipeline as the transport received it.

Implemented in [#7422](https://github.com/Particular/NServiceBus/pull/7422). [Envelope handlers](../envelope-handlers.md) describes the contract that results.

## Consequences

- A transport needs no change to support an envelope format. It surfaces headers and a body as it does for any message. Transport-specific mapping, such as how a native message attribute becomes a header, stays in the transport.
- Endpoints without registered envelope handlers run an empty loop and allocate one small buffer writer object for each message. The writer rents no pooled memory. This cost is accepted.
- No behavior can run before unwrapping, so an operation on the whole transport payload, such as decompression, cannot run first. An envelope handler for a format that compresses its payload has to decompress it itself. This is accepted until a concrete need for a step before unwrapping appears.
- Recoverability does not unwrap. Immediate retries, delayed retries, and the error queue work on the message as the transport received it, and the next receive unwraps a retried message again. Tools that read the error queue see the envelope and the fault headers, not the unwrapped headers. This is accepted because the error queue copy is the message that arrived and can be retried through the same receive path.
- Recoverability and the pipeline can see different message IDs for the same message. Recoverability reads `NServiceBus.MessageId` from the transport headers and falls back to the native message ID. The pipeline reads it from the unwrapped headers. For an envelope that carries its ID only inside the envelope, recoverability log entries, `MessageFaulted` notifications, and the error queue copy use the native message ID, while the pipeline, the outbox, and audit use the unwrapped ID. An envelope handler cannot change the headers that recoverability reads, because the transport builds the error context from the message it received. This is accepted. Exceptions from the pipeline carry both IDs in `Exception.Data`, which lets a reader connect the two.
- The incoming span starts after unwrapping. The span reads the trace context (`NServiceBus.TraceParent`, `traceparent`, `tracestate`, `baggage`), the `NServiceBus.OpenTelemetry.StartNewTrace` header, and the headers it promotes to tags from the unwrapped headers. Before this change the span started before unwrapping and read the transport headers. An envelope that carries the trace context only inside the envelope, such as a CloudEvent in structured mode, then started a new trace, and the trace of the producer was lost.
- Unwrapping is not part of the incoming span. The span duration does not include the time of the envelope handlers. A span that an envelope handler starts is not a child of the incoming span, and the warning that Core logs when a handler fails does not carry the trace ID of the incoming span. This is accepted: unwrapping is the step that decides which trace the message belongs to, so it cannot run inside that trace. A failed unwrap is still visible in the `nservicebus.envelope.unwrapped` or `nservicebus.envelope.unwrap_attempts` metric.
- Components that do not run the Core incoming pipeline, such as the Messaging Bridge and ServiceControl, do not unwrap. The bridge forwards the envelope, and an endpoint that receives it unwraps it if it has a matching envelope handler. This is accepted.
- `IEnvelopeHandler` is a public API that Core maintains like any other. A package can stop using it without a change to Core, which meets the removability constraint. Removing the interface itself would be a breaking change and needs a major version.

## Alternative approaches

### An envelope seam in each transport

Transports already translate native messages into headers and a body, and some have their own envelope, such as the transport message of the Amazon SQS transport. Unwrapping in the transport would run before any Core code. It was rejected because each envelope format would be implemented once for every transport that can carry it. A transport also lacks context that envelope handling needs: whether it runs in an endpoint or in ServiceControl, which queue is the error queue, and whether an outgoing message is an audit message or a reply. This is the alternative most likely to return, because transports already own envelopes of their own.

### A behavior in the transport receive stage

A package could add this behavior without a change to Core. It was rejected because behaviors that run before it would see the wrapped message and could not rely on the message ID. The behavior also cannot replace `ITransportReceiveContext.Message`, so changing the body or the message ID means creating a new `IncomingMessage` and a new context. The incoming physical message stage has a similar limit: `UpdateMessage` replaces the body, but the message ID is fixed and the outbox has read it before that stage starts.

### A translation endpoint

A separate endpoint, similar to the Messaging Bridge, could receive envelopes, unwrap them, and forward NServiceBus messages. It needs no change to Core or to the transports. It was rejected because it adds an endpoint to deploy and operate, and an extra hop for every message.
