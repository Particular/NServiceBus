#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Features;
using Microsoft.Extensions.Logging;
using Sagas;

/// <summary>
/// Lets the persistence opt sagas out, fails the endpoint for sagas that need timeout management but cannot get it, and warns about configurations that are not atomic.
/// </summary>
sealed partial class SagaTimeoutStartupTask(
    SagaTimeoutManagement management,
    SagaMetadataCollection sagas,
    ISagaTimeoutStartupCheck? persistenceCheck,
    bool consistentConfiguration,
    TransportTransactionMode transactionMode,
    ILogger<SagaTimeoutStartupTask> logger) : FeatureStartupTask
{
    protected override async Task OnStart(IMessageSession session, CancellationToken cancellationToken = default)
    {
        foreach (var group in sagas.GroupBy(s => s.SagaType.Assembly))
        {
            var flagged = group.Key.GetCustomAttributes(typeof(SagaUsesTimeoutManagementAttribute), false).Cast<SagaUsesTimeoutManagementAttribute>().Select(a => a.SagaType).ToHashSet();
            foreach (var saga in group.Where(s => flagged.Contains(s.SagaType)))
            {
                saga.UsesTimeoutManagementApis = true;
            }
        }

        if (persistenceCheck is not null && management.PersistenceSupportsTimeoutManagement)
        {
            var candidates = sagas.Select(s => s.SagaEntityType).Distinct().ToArray();
            var unmanageable = await persistenceCheck.FindUnmanageableSagas(candidates, cancellationToken).ConfigureAwait(false);
            foreach (var (sagaDataType, reason) in unmanageable)
            {
                management.OptOutByPersistence(sagaDataType, reason);
                LogOptedOut(sagaDataType.FullName, reason);
            }
        }

        var failures = new List<string>();
        foreach (var saga in sagas.Where(s => s.UsesTimeoutManagementApis))
        {
            if (management.GetUnavailableReason(saga.SagaType, saga.SagaEntityType) is { } reason)
            {
                failures.Add($"'{saga.SagaType.FullName}' uses the saga timeout management APIs but {reason}.");
            }
        }

        if (failures.Count > 0)
        {
            throw new InvalidOperationException($"The endpoint cannot start because saga timeout management is not available for sagas that need it: {string.Join(" ", failures)}");
        }

        if (!consistentConfiguration && sagas.Any(s => management.GetUnavailableReason(s.SagaType, s.SagaEntityType) is null))
        {
            LogNotAtomic(transactionMode);
        }
    }

    protected override Task OnStop(IMessageSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;

    [LoggerMessage(LogLevel.Warning, "Saga timeout management stores the timeout in saga storage and sends the timeout message in separate steps. With transport transaction mode '{TransactionMode}' and without the outbox, a transaction scope or a transaction shared between transport and persistence, a failure can leave a stored timeout without a timeout message. Enable the outbox or use a consistent configuration to get the required guarantee.")]
    partial void LogNotAtomic(TransportTransactionMode transactionMode);

    [LoggerMessage(LogLevel.Warning, "The saga persistence disabled timeout management for saga data '{SagaDataType}': {Reason}")]
    partial void LogOptedOut(string? sagaDataType, string reason);
}
