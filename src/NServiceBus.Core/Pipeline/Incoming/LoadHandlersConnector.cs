#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Transactions;
using Logging;
using Microsoft.Extensions.DependencyInjection;
using Transport;
using Persistence;
using Pipeline;
using Unicast;

class LoadHandlersConnector(MessageHandlerRegistry messageHandlerRegistry, IActivityFactory activityFactory, PipelineMetrics pipelineMetrics) : StageConnector<IIncomingLogicalMessageContext, IInvokeHandlerContext>
{
    public override async Task Invoke(IIncomingLogicalMessageContext context, Func<IInvokeHandlerContext, Task> stage)
    {
        ValidateTransactionMode(context);

        // Builder is a keyed lookup up the parent chain, so read it once and not once per handler.
        var builder = context.Builder;

        var storageSession = builder.GetService<ICompletableSynchronizedStorageSession>()
                             ?? NoOpCompletableSynchronizedStorageSession.Instance;

        await using (storageSession.ConfigureAwait(false))
        {
            await storageSession.Open(context).ConfigureAwait(false);

            var handlersToInvoke = messageHandlerRegistry.GetHandlersFor(context.Message.MessageType);

            if (!context.MessageHandled && handlersToInvoke.Count == 0)
            {
                var error = $"No handlers could be found for message type: {context.Message.MessageType}";
                throw new InvalidOperationException(error);
            }

            if (isDebugIsEnabled)
            {
                LogHandlersInvocation(context, handlersToInvoke);
            }

            // capture the message handler types to add them as tags to applicable metrics. The set of handlers for a
            // message type is fixed after startup, so the joined string is computed once per message type.
            context.PipelineMetricTags.Add(MeterTags.MessageHandlerTypes, handlerTypesTags.GetOrAdd(
                context.Message.MessageType,
                static (_, handlers) => string.Join(';', handlers.Select(x => x.HandlerType.FullName)),
                handlersToInvoke));

            foreach (var messageHandler in handlersToInvoke)
            {
                messageHandler.Initialize(builder);

                var handlingContext = this.CreateInvokeHandlerContext(messageHandler, storageSession, context);

                using (var activity = activityFactory.StartHandlerActivity(messageHandler))
                {
                    try
                    {
                        await stage(handlingContext).ConfigureAwait(false);

                        LegacyStatus.SetOk(activity); // removed in v11, see obsoletes-v10.cs
                    }
#pragma warning disable PS0019
                    catch (Exception ex)
#pragma warning restore PS0019
                    {
                        if (activity is not null)
                        {
                            activityFactory.RecordError(activity, ex, context.Extensions, context.CancellationToken);
                        }
                        throw;
                    }
                }

                if (handlingContext.HandlerInvocationAborted)
                {
                    //if the chain was aborted skip the other handlers
                    break;
                }
            }

            context.MessageHandled = true;
            var persistenceStart = Stopwatch.GetTimestamp();
            await storageSession.CompleteAsync(context.CancellationToken).ConfigureAwait(false);
            pipelineMetrics.RecordPersistenceTime(context, Stopwatch.GetElapsedTime(persistenceStart));
        }
    }

    static void ValidateTransactionMode(IIncomingLogicalMessageContext context)
    {
        var transportTransaction = context.Extensions.Get<TransportTransaction>();

        if (!transportTransaction.TryGet<Transaction>(out var scopeOpenedByTransport))
        {
            return;
        }

        var currentScope = Transaction.Current ?? throw new InvalidOperationException("The TransactionScope created by the transport has been suppressed. " + scopeInconsistencyMessage);

        if (currentScope != scopeOpenedByTransport)
        {
            throw new InvalidOperationException("A TransactionScope has been created that is overriding the one created by the transport. " + scopeInconsistencyMessage);
        }
    }

    static void LogHandlersInvocation(IIncomingLogicalMessageContext context, List<MessageHandler> handlersToInvoke)
    {
        var builder = new StringBuilder($"Processing message type: {context.Message.MessageType}");
        builder.NewLine("Message headers:");

        foreach (var kvp in context.Headers)
        {
            builder.NewLine($"{kvp.Key} : {kvp.Value}");
        }

        builder.NewLine("Handlers to invoke:");

        foreach (var messageHandler in handlersToInvoke)
        {
            builder.NewLine(messageHandler.HandlerType.FullName);
        }

        logger.Debug(builder.ToString());
    }

    readonly ConcurrentDictionary<Type, string> handlerTypesTags = new();

    static readonly ILog logger = LogManager.GetLogger<LoadHandlersConnector>();
    static readonly bool isDebugIsEnabled = logger.IsDebugEnabled;
    static readonly string scopeInconsistencyMessage =
        "This can result in inconsistent data because other enlisting operations won't be committed atomically with the receive transaction. " +
        $"The transport transaction mode must be changed to something other than '{nameof(TransportTransactionMode.TransactionScope)}' before attempting to manually control the TransactionScope in the pipeline.";
}
