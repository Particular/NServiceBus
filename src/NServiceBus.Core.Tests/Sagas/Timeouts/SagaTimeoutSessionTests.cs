#nullable enable

namespace NServiceBus.Core.Tests.Sagas.Timeouts;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Extensibility;
using Fakes;
using NServiceBus.Sagas;
using NUnit.Framework;
using Serialization;
using Unicast.Messages;

[TestFixture]
public class SagaTimeoutSessionTests
{
    [SetUp]
    public void SetUp()
    {
        persister = new FakeSagaTimeoutPersister();
        sagaId = Guid.NewGuid();
    }

    [Test]
    public async Task Should_not_call_the_persister_for_a_new_saga()
    {
        var session = CreateSession(sagaIsNew: true);

        var found = await session.Get(sagaId, "unknown");
        var enumerated = await Enumerate(session);

        Assert.That(found, Is.Null);
        Assert.That(enumerated, Is.Empty);
        Assert.That(persister.Calls, Is.Empty);
    }

    [Test]
    public async Task Should_skip_reads_when_the_saga_has_no_stored_timeouts()
    {
        var session = CreateSession();

        _ = await session.Get(sagaId, "unknown");
        _ = await Enumerate(session);

        Assert.That(string.Join(",", persister.Calls), Is.EqualTo("HasTimeouts"));
    }

    [Test]
    public async Task Should_include_changes_of_the_current_message_in_reads()
    {
        var stored = Store("stored", "a");
        var removed = Store("removed", "b");
        var session = CreateSession();
        session.Request(Record("added", "c"));
        _ = await session.Cancel(sagaId, removed.TimeoutId);
        _ = await session.Reschedule(sagaId, stored.TimeoutId, DateTimeOffset.UtcNow.AddHours(2));

        var ids = (await Enumerate(session)).Select(r => r.TimeoutId).Order().ToArray();

        Assert.That(string.Join(",", ids), Is.EqualTo("added,stored"));
        Assert.That(await session.Get(sagaId, "removed"), Is.Null);
        Assert.That((await session.Get(sagaId, "stored"))!.Version, Is.EqualTo(2));
    }

    [Test]
    public async Task Should_apply_changes_in_call_order_and_return_only_the_final_reschedule_for_dispatch()
    {
        var stored = Store("stored", "a");
        var session = CreateSession();
        var first = DateTimeOffset.UtcNow.AddHours(1);
        var second = DateTimeOffset.UtcNow.AddHours(2);

        _ = await session.Reschedule(sagaId, stored.TimeoutId, first);
        _ = await session.Reschedule(sagaId, stored.TimeoutId, second);
        var toDispatch = await session.Apply(sagaId);

        Assert.That(string.Join(",", persister.Calls), Is.EqualTo("HasTimeouts,Get:stored,Reschedule:stored:2,Reschedule:stored:3"));
        Assert.That(toDispatch, Has.Count.EqualTo(1));
        Assert.That(toDispatch[0].DueAt, Is.EqualTo(second));
        Assert.That(toDispatch[0].Version, Is.EqualTo(3));
        Assert.That(toDispatch[0].MessageId, Is.Not.EqualTo(stored.MessageId));
        Assert.That(toDispatch[0].Payload.ToArray(), Is.EqualTo(stored.Payload.ToArray()), "The stored payload bytes are reused unchanged");
    }

    [Test]
    public async Task Should_not_dispatch_a_rescheduled_timeout_that_was_canceled_afterwards()
    {
        var stored = Store("stored", "a");
        var session = CreateSession();

        _ = await session.Reschedule(sagaId, stored.TimeoutId, DateTimeOffset.UtcNow.AddHours(1));
        _ = await session.Cancel(sagaId, stored.TimeoutId);
        var toDispatch = await session.Apply(sagaId);

        Assert.That(toDispatch, Is.Empty);
        Assert.That(persister.Stored, Is.Empty);
    }

    [Test]
    public async Task Should_report_a_rejection_for_an_unknown_timeout_and_change_nothing()
    {
        var session = CreateSession();

        var rescheduled = await session.Reschedule(sagaId, "unknown", DateTimeOffset.UtcNow);
        var canceled = await session.Cancel(sagaId, "unknown");
        var toDispatch = await session.Apply(sagaId);

        Assert.That(rescheduled, Is.False);
        Assert.That(canceled, Is.False);
        Assert.That(toDispatch, Is.Empty);
        Assert.That(session.Changes.Select(c => (c.Kind, c.RejectedReason, c.RequestedChange)), Is.EqualTo(new[]
        {
            (SagaTimeoutChangeKind.Rejected, "timeoutNotFound", "reschedule"),
            (SagaTimeoutChangeKind.Rejected, "timeoutNotFound", "cancel")
        }));
    }

    [Test]
    public async Task Should_treat_a_changed_payload_of_a_tracked_timeout_as_a_reschedule_at_the_same_due_time()
    {
        var stored = Store("stored", "original");
        var session = CreateSession();
        var tracked = Track(session, stored);

        tracked.Payload.Name = "edited";
        var toDispatch = await session.Apply(sagaId);

        Assert.That(toDispatch, Has.Count.EqualTo(1));
        Assert.That(toDispatch[0].DueAt, Is.EqualTo(stored.DueAt));
        Assert.That(toDispatch[0].Version, Is.EqualTo(2));
        Assert.That(Encoding.UTF8.GetString(toDispatch[0].Payload.Span), Is.EqualTo("edited"));
        Assert.That(persister.Stored["stored"].MessageId, Is.Not.EqualTo(stored.MessageId));
    }

    [Test]
    public async Task Should_not_reschedule_an_unchanged_tracked_timeout()
    {
        var stored = Store("stored", "original");
        var session = CreateSession();
        _ = Track(session, stored);

        var toDispatch = await session.Apply(sagaId);

        Assert.That(toDispatch, Is.Empty);
        Assert.That(persister.Stored["stored"], Is.SameAs(stored));
    }

    [Test]
    public async Task A_cancel_should_win_over_a_payload_edit()
    {
        var stored = Store("stored", "original");
        var session = CreateSession();
        var tracked = Track(session, stored);

        tracked.Payload.Name = "edited";
        _ = await session.Cancel(sagaId, stored.TimeoutId);
        var toDispatch = await session.Apply(sagaId);

        Assert.That(toDispatch, Is.Empty);
        Assert.That(persister.Stored, Is.Empty);
    }

    [Test]
    public async Task An_explicit_reschedule_should_carry_the_edited_payload()
    {
        var stored = Store("stored", "original");
        var session = CreateSession();
        var tracked = Track(session, stored);

        tracked.Payload.Name = "edited";
        _ = await session.Reschedule(sagaId, stored.TimeoutId, DateTimeOffset.UtcNow.AddHours(1));
        var toDispatch = await session.Apply(sagaId);

        Assert.That(toDispatch, Has.Count.EqualTo(1));
        Assert.That(toDispatch[0].Version, Is.EqualTo(2), "The explicit reschedule already carries the edit, so there is no second reschedule");
        Assert.That(Encoding.UTF8.GetString(toDispatch[0].Payload.Span), Is.EqualTo("edited"));
    }

    [Test]
    public async Task Should_remove_the_timeout_that_fired()
    {
        var fired = Store("fired", "a");
        var session = CreateSession(firedTimeout: fired);

        _ = await session.Apply(sagaId);

        Assert.That(persister.Stored, Is.Empty);
        Assert.That(session.Changes.Single().Kind, Is.EqualTo(SagaTimeoutChangeKind.Triggered));
    }

    [Test]
    public async Task Should_keep_the_timeout_that_fired_when_the_handler_rescheduled_it()
    {
        var fired = Store("fired", "a");
        var session = CreateSession(firedTimeout: fired);

        _ = await session.Reschedule(sagaId, fired.TimeoutId, DateTimeOffset.UtcNow.AddHours(1));
        var toDispatch = await session.Apply(sagaId);

        Assert.That(toDispatch, Has.Count.EqualTo(1));
        Assert.That(persister.Stored["fired"].Version, Is.EqualTo(2));
        Assert.That(persister.Calls, Does.Not.Contain("MarkFired:fired"));
    }

    [Test]
    public async Task Should_mark_the_timeout_that_fired_before_the_saga_completes()
    {
        var fired = Store("fired", "a");
        var session = CreateSession(firedTimeout: fired);

        await session.MarkFiredBeforeComplete(sagaId);

        Assert.That(persister.Calls, Does.Contain("MarkFired:fired"));
    }

    [Test]
    public void Unavailable_session_should_name_the_saga_and_the_reason()
    {
        var session = SagaTimeoutSession.CreateUnavailable(typeof(SagaTimeoutSessionTests), "the reason");

        var exception = Assert.Throws<InvalidOperationException>(() => session.ThrowIfUnavailable("FindTimeouts"))!;

        Assert.That(exception.Message, Does.Contain("FindTimeouts").And.Contain(typeof(SagaTimeoutSessionTests).FullName).And.Contain("the reason"));
    }

    SagaTimeoutSession CreateSession(bool sagaIsNew = false, SagaTimeoutRecord? firedTimeout = null) =>
        SagaTimeoutSession.CreateActive(typeof(SagaTimeoutSessionTests), typeof(TestTimeout), persister, null, new SagaTimeoutSerializer(new NameSerializer(), new MessageDeserializerResolver(new NameSerializer(), [])),
            new MessageMetadataRegistry(), new FakeSynchronizedStorageSession(), new ContextBag(), sagaIsNew, firedTimeout);

    SagaTimeoutRecord Record(string id, string name) =>
        new(id, sagaId, typeof(TestTimeout), Guid.NewGuid().ToString(), 1, typeof(TestTimeout).FullName!, DateTimeOffset.UtcNow.AddMinutes(30), "text/test", Encoding.UTF8.GetBytes(name), new Dictionary<string, string>());

    SagaTimeoutRecord Store(string id, string name)
    {
        var record = Record(id, name);
        persister.Stored[id] = record;
        return record;
    }

    static SagaTimeout<TestTimeout> Track(SagaTimeoutSession session, SagaTimeoutRecord record)
    {
        var payload = new TestTimeout { Name = Encoding.UTF8.GetString(record.Payload.Span) };
        var timeout = new SagaTimeout<TestTimeout>(record, payload, session.Serializer.Serialize(payload));
        session.Track(timeout);
        return timeout;
    }

    async Task<List<SagaTimeoutRecord>> Enumerate(SagaTimeoutSession session, CancellationToken cancellationToken = default)
    {
        var records = new List<SagaTimeoutRecord>();
        await foreach (var record in session.Enumerate(sagaId, new SagaTimeoutFilter(), cancellationToken))
        {
            records.Add(record);
        }

        return records;
    }

    FakeSagaTimeoutPersister persister = null!;
    Guid sagaId;

    sealed class TestTimeout
    {
        public string Name { get; set; } = "";
    }

    sealed class NameSerializer : IMessageSerializer
    {
        public string ContentType => "text/test";

        public void Serialize(object message, Stream stream) => stream.Write(Encoding.UTF8.GetBytes(((TestTimeout)message).Name));

        public object[] Deserialize(ReadOnlyMemory<byte> body, IList<Type>? messageTypes = null) => [new TestTimeout { Name = Encoding.UTF8.GetString(body.Span) }];
    }
}
