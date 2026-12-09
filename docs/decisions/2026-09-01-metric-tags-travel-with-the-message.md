# Metric tags travel with the message, and each instrument names the tags it reports

**Date:** 2026-09-01
**Pull request:** [#7912](https://github.com/Particular/NServiceBus/pull/7912) (per-instrument tags, `IMetricsTags`), [#7936](https://github.com/Particular/NServiceBus/pull/7936) (queue and discriminator defaults), both merged to `master` with [#8084](https://github.com/Particular/NServiceBus/pull/8084). The first design is [#7077](https://github.com/Particular/NServiceBus/pull/7077) and [Platform#801](https://github.com/Particular/Platform/pull/801).
**Related:**

- [2024-07-15 processing and critical time recording points](2024-07-15-processing-and-critical-time-recording-points.md) records two instruments that use these tags
- [Customer request for custom tags](https://discuss.particular.net/t/adding-custom-tags-values-to-nsb-metrics/4631)

## Context

The pipeline knows different facts at different stages. The message type is known only after deserialization. The handler types are known only after the handlers are loaded. Metrics recorded later in the pipeline, such as processing time, must carry these facts. Metrics recorded in recoverability must carry them too.

Platform decided this in 2024 (#7077, NServiceBus 9.1):

- A custom class, `IncomingPipelineMetricTags`, accumulates the tags. `TagList` cannot be queried.
- The class is in the root context bag, so the processing and recoverability pipelines share it.
- The class is public, so a transport can create it and add tags before the pipeline runs. Otherwise, the `MessageContext` constructor creates it with `GetOrCreate`.
- Every instrument adds its tags inline. A shared method for common tags is a risk: an addition to it changes every metric and can cause a cardinality explosion.

A customer asked to add, change and remove tags on the Core metrics. #7912 records three constraints:

- Keep the public API small. A public type is a permanent SemVer commitment.
- Reuse the OpenTelemetry and `System.Diagnostics` concepts (tags, instruments, `TagList`).
- Let the user set different tags on different instruments, from inside the pipeline, where the message is known.

## Decision

1. **One collection per message, in the root context bag.** `MainPipelineExecutor` resolves the internal `PipelineMetricTags` from `MessageContext.Extensions` once per message. All pipeline contexts and the recoverability context read the same instance through the `PipelineMetricTags` extension.
2. **Core adds message-wide tags with `Add`, and the first value wins.** `DeserializeMessageConnector` adds the message type. `LoadHandlersConnector` adds the handler types. A physical message can contain more than one logical message, so the first one sets the tag (#7129). `Add` is internal.
3. **The public API is `IMetricsTags.AddOrOverride(tagKey, value, instrumentName)`.** Code in the pipeline reaches it with the `MetricTags` extension property on `IBehaviorContext`. The tag applies only to that instrument. A later call for the same key replaces the value. The tag replaces the value that Core reports for that key.
4. **Each record method still names its tag keys.** `PipelineMetrics.ApplyTags` copies a message-wide tag only if its key is in the list of that instrument. This keeps the Platform rule for the tags that Core adds.
5. **Queue and discriminator are the only defaults.** `PipelineMetrics` puts them in `DefaultMetricTags`, and every record method starts from it (#7936). A send-only endpoint has no input queue, so both tags are omitted.
6. **`IncomingPipelineMetricTags` is obsolete.** `IncomingPipelineMetricTags`, public since 9.1, does not work from 10.3. It stays in `obsoletes-v10.cs` as an obsolete type that causes a compile error, so code that uses it gets a message that names the replacement, and it is removed in 11. This approach does not break semver as it was never documented, was meant to be used by the transports and none of the transports use it, and the OpenTelemetry support was experimental before the 10.3 release of Core. Users use `IMetricsTags` through the `MetricTags` extension property on `IBehaviorContext` instead.

## Consequences

- The Platform rule "add tags inline" changed in two places. A default list now exists, but it contains only the two endpoint tags, which have one value for each endpoint. A user override bypasses the key list of the instrument. This is accepted: the user names the instrument, so the intent is explicit. The cardinality risk of an override belongs to the user.
- An override can replace a Core tag, for example `nservicebus.message_type`. Dashboards that group by that tag then show the user value. Accepted; this is the requested capability.
- A transport can no longer add tags before the pipeline runs. The `MetricTags` extension on `MessageContext` is internal. No known transport used this. If a transport needs it, a public accessor is the follow-up.
- Recoverability sees the tags only if the transport passes the same `ContextBag` to `MessageContext` and `ErrorContext`, as `LearningTransportMessagePump` does. This was already true in the Platform design.
- One `PipelineMetricTags` object is allocated for each message, also when no instrument is enabled. The message type and handler types use dedicated fields, and the dictionaries are created only on first use, so the common path allocates only that object.

## Alternative approaches

The point of leverage is where the tags come from: from the pipeline state that NServiceBus controls, or from the ambient trace.

### Copy the tags of the ambient `Activity`

Read the tags of `Activity.Current` when the metric is recorded. This needs almost no new API and reuses OpenTelemetry. #7912 rejected it: the ambient activity is not under NServiceBus control, so a user who replaces `Activity.Current` makes the tags unpredictable. It also cannot vary the tags by instrument.

### Keep `IncomingPipelineMetricTags` public and add per-instrument methods to it

This avoids a removal. #7912 rejected it: the class carries per-instrument storage, `ApplyTags` and `TagList` code that only Core calls. An interface with one method is a smaller SemVer commitment.

### Read the message type from the `EnclosedMessageTypes` header

This makes the message type available at the start of the pipeline. Platform rejected it: the parse is expensive and must be cached, and it assumes the contents of the header. Deserialization knows the type.

### Force transports to create the tag collection

Platform considered this, with a transport test to enforce it. Platform chose `GetOrCreate` in the `MessageContext` constructor instead and did not record why. It is not relevant now, because transports cannot add tags.
