# Reply in the envelope format of the incoming message

Status: Proposed. This proposal is not accepted. It records a design under investigation so that it can be reviewed before any code is written.

This record builds on [Wrap envelopes in Core for sends and publishes](2026-12-08-wrap-envelopes-in-core.md), which introduces the wrap decision and envelope wrappers. It covers `Reply` and `ReplyToOriginator`.

## Context

The CloudEvents package records these requirements for replies in its receive-only decision:

- A reply uses the envelope and serializer of the message it replies to, unless configuration overrides them.
- `Reply` and `ReplyToOriginator` are supported.

Two things are missing in Core and in the package to meet them.

**Where a reply goes.** `ReplyConnector` sends a reply to the incoming `NServiceBus.ReplyToAddress`, or to an explicit destination, without a routing lookup ([code](../../src/NServiceBus.Core/Routing/Routers/ReplyConnector.cs)). A new saga stores the same header as `Originator` ([code](../../src/NServiceBus.Core/Sagas/SagaPersistenceBehavior.cs)), and `ReplyToOriginator` replies to `Originator` as an explicit destination ([code](../../src/NServiceBus.Core/Sagas/Saga.cs)). CloudEvents defines no reply address. The package sets `NServiceBus.ReplyToAddress` from `source`, which "identifies the context in which an event happened" and whose meaning the producer defines. Real producers put values there that no transport can send to: Event Grid uses an Azure resource path, the CloudEvents S3 adapter uses `aws:s3.{region}.{bucket}`, and Dapr uses the publishing application ID. A proposal in the package, not agreed, expects replies to use `source`, either because the producer puts a destination there or through a mapping that the replying endpoint configures.

**Which format a reply uses.** No envelope handler result tells the pipeline which format a message arrived in ([code](../../src/NServiceBus.Core/Envelopes/IEnvelopeHandler.cs)). `ReplyToOriginator` usually runs while a later message is handled, so the format of the message that started the saga has to be stored with the saga. Saga data has `Originator` and `OriginalMessageId` and no other metadata ([code](../../src/NServiceBus.Core/Sagas/IContainSagaData.cs)).

### Where saga persisters could store the format

Every maintained saga persister except NHibernate has a place outside the user's saga data where it could store the format without a schema change. [Appendix A](#appendix-a-saga-persisters) has the details for each persister. In summary:

- The format is known when the saga starts, so a persister has to write it only when it inserts the saga. SQL Persistence writes its metadata column only on insert, which is enough.
- MongoDB, Cosmos DB, and DynamoDB rebuild the stored document on every update, so they have to read the format on `Get` and write it again. An older version of these persisters drops it on its first update, which matters during a rolling upgrade.
- NHibernate maps the saga data class to columns and needs a schema change that users apply.
- Every persister needs a release, because `ISagaPersister` receives `IContainSagaData`, which has no place for the format. Today the `ContextBag` passed to `Save`, `Update`, and `Get` is the only channel between Core and a persister for such a value.
- Other planned work in Core needs persisters to store and return data with a saga instance beyond `IContainSagaData` as well, and persisters are expected to adopt such a seam one at a time. Internal context was consulted.

## Decision

Proposed:

1. **Map `source` to a reply address in the envelope handler.** The package lets users configure reply address rules, and the envelope handler applies them when it unwraps a message. The first matching rule sets `NServiceBus.ReplyToAddress`. A rule can be:
   - an exact `source` value with a destination, for example an Event Grid resource path and the queue of the system behind it;
   - a function from `source`, and the other attributes of the event, to a destination or nothing;
   - "`source` is the reply address", for producers that put their queue name in `source`.

   When no rule matches, the handler does not set `NServiceBus.ReplyToAddress` from `source`. A transport value, such as the native `ReplyTo` on Azure Service Bus, stays. Without one, `Reply` fails with Core's existing "No `ReplyToAddress` found" exception, and a saga started by the message has no `Originator`, so `ReplyToOriginator` fails with Core's existing exception. Core needs no change for this step.
2. **Record the incoming format.** An envelope handler that unwraps a message records its format, in the same form as a wrap decision, in the transport `ContextBag`. The pipeline contexts for the message are children of that bag ([envelope handlers](../envelope-handlers.md#inputs)). The format does not need the content type. A reply's serializer comes from the `NServiceBus.ContentType` of the incoming message, as [The serializer](2026-12-08-wrap-envelopes-in-core.md#the-serializer) describes. The spike (PR #8101) implements this step under `EnvelopeFormat.ContextBagKey`, and only `Reply` reads the key.
3. **Reply in the incoming format.** For a `Reply`, the decision step from the send and publish proposal uses the recorded format as the default, below the options of the reply. That decision step recognizes replies by the `NServiceBus.MessageIntent` header and skips them, so this step extends it to replies. Without an envelope, a reply already uses the serializer of the incoming message, as [The serializer](2026-12-08-wrap-envelopes-in-core.md#the-serializer) proposes; the recorded format extends that to the envelope. The spike (PR #8101) implements this step. The endpoint default does not apply to `Reply`.
4. **Store the format with the saga through a general [saga metadata seam](https://github.com/Particular/NServiceBus/issues/TODO-SAGA-METADATA-ISSUE).** This proposal waits for Core to add a seam through which saga persisters store and return data with a saga instance beyond `IContainSagaData`, instead of defining a contract of its own. When a message starts a saga, Core stores the content type of the message and, when it arrived in an envelope, its format through that seam. `ReplyToOriginator` adds the stored values to the reply options. Until the seam exists, and for a persister that has not adopted it, `ReplyToOriginator` uses the endpoint default format and the main serializer.

## Consequences

- **Producers that put a resource path in `source` need a rule before an endpoint can reply to them.** Mitigation: the function rule maps whole families of `source` values, and the documentation shows the producers from the package samples. Accepted for the rest.
- **The reply address is fixed when the message is received.** A saga stores the mapped address as `Originator`, so changing a rule does not change where a running saga replies. Mitigation: `ReplyOptions.SetDestination` still overrides the destination for one reply.
- **Unmatched `source` values change behavior.** Today the package always maps `source` to `NServiceBus.ReplyToAddress`, and that reply scenario is documented as unsupported. With rules, an unmatched `source` no longer becomes the reply address. Accepted when sending ships in a major version of the package; until then, a default "`source` is the reply address" rule keeps today's behavior.
- **On Azure Service Bus, the native `ReplyTo` wins when no rule matches**, and a rule wins over it. This answers the question the package proposal left open for that transport.
- **The spike does not map `source`.** The spike (PR #8101) writes the reply address as a `replyto` attribute, which is not one of the rules in step 1. A real format needs step 1 or an equivalent that sets `NServiceBus.ReplyToAddress` from the envelope. Without one, `Reply` fails with Core's "No `ReplyToAddress` found" exception.
- **`ReplyToOriginator` depends on persister releases.** Until a persister stores the format, `ReplyToOriginator` replies in the endpoint default format, which is usually not the format the originator sent. Mitigation: the persisters with a metadata place can add it without a schema change, starting with SQL Persistence. NHibernate needs a schema change. Accepted that NHibernate users do not get `ReplyToOriginator` in the incoming format until then.
- **Sagas started before the upgrade have no stored format.** They reply in the endpoint default. Accepted, because no format was recorded when they started.
- **A reply in the incoming content mode can be unreadable for its producer.** The recorded format includes the content mode. A CloudEvent that arrives in binary mode through native Amazon SQS message attributes would be answered in binary mode, which the SQS transport writes into one message attribute or the message body, so a producer outside NServiceBus cannot read it. Mitigation: the reply options can choose structured mode. Binary mode is available only on a transport that supports it, so a decision step that knows the transport's support could answer in structured mode on Amazon SQS on its own. How it learns that is open question 5 in [Wrap envelopes in Core for sends and publishes](2026-12-08-wrap-envelopes-in-core.md#open-questions).
- **`ReplyToOriginator` in the incoming format waits for the saga metadata seam.** Until Core adds it, this requirement is not met, for envelopes and for the serializer alone. Accepted, because building a contract for this proposal only would give persisters two contracts for the same purpose. The seam has to be documented with the other contracts for downstream components and covered by the persistence tests when it is added. The spike (PR #8101) does not build the seam. Its `ReplyToOriginator` uses the endpoint default format and the main serializer, and the seam remains the blocker for step 4.

## Alternative approaches

### Derive the reply format from the reply address mapping

The reply address rules could also hold the envelope, content mode, and serializer. The saga already stores the mapped address as `Originator`, so `ReplyToOriginator` would look up `Originator` in the rules again and need no extra saga state or persister changes. A rule change would also apply to running sagas.

It is rejected for now so that storing the format with the saga can be explored first. Its downsides:

- Only the rules can tell an NServiceBus sender that wraps from one that does not. A system that uses CloudEvents for all communication needs a rule for every peer that expects wrapped replies; without one, `ReplyToOriginator` sends unwrapped.
- All messages with the same reply address get one reply format, even when a producer sends both structured and binary events.
- `ReplyToOriginator` would not use the format of the message that started the saga, so the requirement would have to be reworded.

It is the fallback if the persister prototype shows that persisters cannot store the format.

### Map the reply address in Core when replying

`ReplyConnector` could call a mapping from the incoming `NServiceBus.ReplyToAddress` to a destination. A rule change would then apply to running sagas too. It was not chosen because the mapping is specific to the envelope format, needs a new Core API, and the handler already has the attributes the rules need.

### Encode the format into `Originator`

Every persister stores `Originator` as a string, so encoding the format into it needs no persister change. It was not chosen because an endpoint on an older Core version would reply to the encoded value during a rolling upgrade. NHibernate also maps `Originator` without a length, so the column probably has the NHibernate default of 255 characters, which an encoded value could exceed. This was not verified against a generated schema.

### Read the reply address from an extension attribute

The producer could set a reply address in an extension attribute. No standard attribute exists, so each integration needs its own agreement with the producer. A function rule can read any attribute, so this is one form of the rules above.

## Open questions

Ranked by how much each blocks the design, with the smallest prototype that would settle it.

1. **Does the saga metadata seam fit the format?** It depends on the shape of the seam when Core adds it. Prototype, once the seam exists: store the content type and format through it in the Learning persister and in SQL Persistence, and run an acceptance test where a saga started by a CloudEvent calls `ReplyToOriginator` while it handles a later message. If persisters cannot store it, use [Derive the reply format from the reply address mapping](#derive-the-reply-format-from-the-reply-address-mapping).
2. **Do the reply address rules cover real producers?** Prototype: in the package, rules for an Event Grid resource path and for a Dapr application ID, in an acceptance test where a saga started by each replies, and a test that an unmatched `source` fails the reply with Core's exception.
3. **Which form does the recorded format take?** It has to be readable by the decision step and storable as a string by persisters. The spike (PR #8101) records `{wrapper full name}|{options}` from its structured handler, and `When_replying_with_envelope_format_of_incoming_message` checks a reply in that format. Storage by a persister is not tested. Prototype: store the string through one persister and read it back in an acceptance test.
4. **What does an envelope handler do with an existing transport reply address?** Prototype: an Azure Service Bus acceptance test with a native `ReplyTo` and a matching and a non-matching rule.

## Appendix A: saga persisters

Checked against the default branch of each repository. The Service Fabric persister is archived and was not checked.

| Persister | How saga data is stored | Place for extra metadata | Kept when an update rewrites the saga |
|---|---|---|---|
| Learning (Core) | One JSON file containing the saga data only ([code](../../src/NServiceBus.Core/Persistence/Learning/SagaPersister/SagaStorageFile.cs)) | None. Core owns the file format, so it can add one. | Not applicable |
| Non-durable | In-memory entry with the serialized saga data, correlation ID, and version ([code](https://github.com/Particular/NServiceBus.Persistence.NonDurable/blob/a1e3d6faee5284b06e693753a40ebf48cc3384c8/src/NServiceBus.Persistence.NonDurable/SagaPersister/SagaEntry.cs)) | None, but the entry is internal and not durable, so adding a field has no compatibility cost | Not applicable |
| SQL | Table row with a `Metadata` column that holds a JSON dictionary with `Originator` and `OriginalMessageId` ([save](https://github.com/Particular/NServiceBus.Persistence.Sql/blob/ebb6f048a5216fcf38ac0c908eff87c810c2ac4c/src/SqlPersistence/Saga/SagaPersister_Save.cs), [get](https://github.com/Particular/NServiceBus.Persistence.Sql/blob/ebb6f048a5216fcf38ac0c908eff87c810c2ac4c/src/SqlPersistence/Saga/SagaPersister_Get.cs)) | Yes. A new key in the `Metadata` dictionary needs no schema change, and the reader looks keys up by name. | Yes. Only insert writes `Metadata`, and update does not touch the column ([code](https://github.com/Particular/NServiceBus.Persistence.Sql/blob/ebb6f048a5216fcf38ac0c908eff87c810c2ac4c/src/SqlPersistence/Saga/SqlDialect_MsSqlServer.cs)). The format is known when the saga starts, so writing it on insert is enough, and older versions keep it. |
| NHibernate | The saga data class is mapped to table columns by convention, `Originator` included ([code](https://github.com/Particular/NServiceBus.NHibernate/blob/b5c6a36d38e9c19b69ff18bdc01e9ce91a038001/src/NServiceBus.NHibernate/SagaPersisters/SagaModelMapper.cs)) | No. A new column or table is a schema change that users apply. | Not applicable |
| MongoDB | BSON document of the saga data plus a version element; class maps ignore extra elements ([persister](https://github.com/Particular/NServiceBus.Storage.MongoDB/blob/7b6744b9434f09244984804c72a609926566cde2/src/NServiceBus.Storage.MongoDB/Sagas/SagaPersister.cs), [storage](https://github.com/Particular/NServiceBus.Storage.MongoDB/blob/7b6744b9434f09244984804c72a609926566cde2/src/NServiceBus.Storage.MongoDB/Sagas/SagaStorage.cs)) | Yes. A new element needs no schema change. | No. Update replaces the whole document from the saga data, so the persister has to read the element on `Get` and write it again. Older versions drop it on their first update. |
| Cosmos DB | JSON document of the saga data plus a `_NServiceBus-Persistence-Metadata` object ([code](https://github.com/Particular/NServiceBus.Persistence.CosmosDB/blob/1d9b048a225854e42642195b07363485f8a79488/src/NServiceBus.Persistence.CosmosDB/Saga/SagaOperations.cs)) | Yes, as a new key in the metadata object | No. The metadata object is rebuilt on every save and replace. The persister already carries one value through the `ContextBag` for migrated sagas and would carry the format the same way. Older versions drop it on their first update. |
| DynamoDB | Item with the saga data attributes plus an `NServiceBus_Metadata` map ([code](https://github.com/Particular/NServiceBus.Persistence.DynamoDB/blob/4d53203b62b5a728712fa7e91e5dc749d0eccc26/src/NServiceBus.Persistence.DynamoDB/Saga/SagaPersister.cs)) | Yes, as a new key in the metadata map | No. The item, including the map, is rebuilt on every `Put`. Older versions drop it on their first update. |
| Azure Table | Entity with one property per saga data property ([persister](https://github.com/Particular/NServiceBus.Persistence.AzureTable/blob/e96cc6b1558a20609bc161717ac41d5a97d3fcef/src/NServiceBus.Persistence.AzureTable/SagaPersisters/AzureSagaPersister.cs), [mapping](https://github.com/Particular/NServiceBus.Persistence.AzureTable/blob/e96cc6b1558a20609bc161717ac41d5a97d3fcef/src/NServiceBus.Persistence.AzureTable/SagaPersisters/TableEntityExtensions.cs)) | Yes. Tables have no schema, and reading maps only the saga data properties. | Yes. Update writes the saga data into the entity that `Get` loaded, so an extra property stays, including with older versions. Inferred from the code, not tested. |
| RavenDB | `SagaDataContainer` document that wraps the saga data, with a schema version in the document metadata ([persister](https://github.com/Particular/NServiceBus.RavenDB/blob/09964eb52527d0de3c2d52c9bb0c2f7922ee1f5f/src/NServiceBus.RavenDB/SagaPersister/SagaPersister.cs), [container](https://github.com/Particular/NServiceBus.RavenDB/blob/09964eb52527d0de3c2d52c9bb0c2f7922ee1f5f/src/NServiceBus.RavenDB/SagaPersister/SagaDataContainer.cs)) | Yes, as a document metadata entry or a container property | Probably for a metadata entry, because update stores the container that `Get` loaded. Not verified; a container property added by a newer version would be lost when an older version loads and saves the container. |

