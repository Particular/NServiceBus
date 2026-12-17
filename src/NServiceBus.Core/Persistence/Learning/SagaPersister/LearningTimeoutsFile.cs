#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Sagas;

/// <summary>
/// The timeouts of one saga, stored next to the saga file. The saga file is locked while the saga is processed, which also protects this file.
/// </summary>
static class LearningTimeoutsFile
{
    public static bool Exists(string path) => File.Exists(path);

    public static async Task<List<SagaTimeoutRecord>> Read(string path, Type sagaDataType, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.Asynchronous);
        await using var _ = stream.ConfigureAwait(false);
        var stored = await JsonSerializer.DeserializeAsync(stream, LearningTimeoutsJsonContext.Default.ListStoredTimeout, cancellationToken).ConfigureAwait(false);
        return stored?.ConvertAll(t => t.ToRecord(sagaDataType)) ?? [];
    }

    public static async Task Write(string path, List<SagaTimeoutRecord> timeouts, CancellationToken cancellationToken = default)
    {
        if (timeouts.Count == 0)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return;
        }

        var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
        await using var _ = stream.ConfigureAwait(false);
        await JsonSerializer.SerializeAsync(stream, timeouts.ConvertAll(StoredTimeout.From), LearningTimeoutsJsonContext.Default.ListStoredTimeout, cancellationToken).ConfigureAwait(false);
    }

    internal sealed class StoredTimeout
    {
        public required string TimeoutId { get; init; }
        public required Guid SagaId { get; init; }
        public required string MessageId { get; init; }
        public required long Version { get; init; }
        public required string TypeName { get; init; }
        public required DateTimeOffset DueAt { get; init; }
        public required string ContentType { get; init; }
        public required byte[] Payload { get; init; }
        public required Dictionary<string, string> Headers { get; init; }

        public static StoredTimeout From(SagaTimeoutRecord record) => new()
        {
            TimeoutId = record.TimeoutId,
            SagaId = record.SagaId,
            MessageId = record.MessageId,
            Version = record.Version,
            TypeName = record.TypeName,
            DueAt = record.DueAt,
            ContentType = record.ContentType,
            Payload = record.Payload.ToArray(),
            Headers = record.Headers.ToDictionary(h => h.Key, h => h.Value)
        };

        public SagaTimeoutRecord ToRecord(Type sagaDataType) => new(TimeoutId, SagaId, sagaDataType, MessageId, Version, TypeName, DueAt, ContentType, Payload, Headers);
    }
}

[JsonSerializable(typeof(List<LearningTimeoutsFile.StoredTimeout>))]
sealed partial class LearningTimeoutsJsonContext : JsonSerializerContext;
