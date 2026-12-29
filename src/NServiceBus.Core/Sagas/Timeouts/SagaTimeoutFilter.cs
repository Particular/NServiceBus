#nullable enable

namespace NServiceBus.Sagas;

using System;
using System.Diagnostics.CodeAnalysis;

/// <summary>
/// Restricts the timeouts returned by <see cref="ISagaTimeoutPersister.Enumerate"/>.
/// </summary>
/// <param name="TypeName">When set, only timeouts of this message type name.</param>
/// <param name="DueFrom">When set, only timeouts due at or after this time.</param>
/// <param name="DueTo">When set, only timeouts due at or before this time.</param>
[Experimental("NSBEXP0001")]
public sealed record SagaTimeoutFilter(string? TypeName = null, DateTimeOffset? DueFrom = null, DateTimeOffset? DueTo = null);
