#nullable enable

namespace NServiceBus.Sagas;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Optional hook a persistence registers next to <see cref="ISagaTimeoutPersister"/> to opt sagas out of timeout management at startup,
/// for example when the storage the timeouts need is not deployed.
/// </summary>
[Experimental("NSBEXP0001")]
public interface ISagaTimeoutStartupCheck
{
    /// <summary>
    /// Returns the saga data types that cannot be managed in the current storage, mapped to the reason.
    /// </summary>
    Task<IReadOnlyDictionary<Type, string>> FindUnmanageableSagas(IReadOnlyCollection<Type> sagaDataTypes, CancellationToken cancellationToken = default);
}
