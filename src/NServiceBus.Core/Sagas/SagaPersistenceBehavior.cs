namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Logging;
using Pipeline;
using Sagas;
using Support;

class SagaPersistenceBehavior(ISagaPersister persister, ISagaIdGenerator sagaIdGenerator, SagaMetadataCollection sagaMetadataCollection, IServiceProvider serviceProvider, PipelineMetrics pipelineMetrics, SagaTimeoutBehaviorDependencies timeouts)
    : IBehavior<IInvokeHandlerContext, IInvokeHandlerContext>
{
    public async Task Invoke(IInvokeHandlerContext context, Func<IInvokeHandlerContext, Task> next)
    {
        var isTimeoutMessage = IsTimeoutMessage(context.Headers);
        var isTimeoutHandler = context.MessageHandler.IsTimeoutHandler;

        if (isTimeoutHandler && !isTimeoutMessage)
        {
            return;
        }

        if (!isTimeoutHandler && isTimeoutMessage)
        {
            return;
        }

        RemoveSagaHeadersIfProcessingAEvent(context);

        if (context.MessageHandler.Instance is not Saga saga)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var currentSagaMetadata = sagaMetadataCollection.Find(context.MessageHandler.Instance.GetType());

        if (context.Headers.TryGetValue(Headers.SagaType, out var targetSagaTypeString) && context.Headers.TryGetValue(Headers.SagaId, out var targetSagaId))
        {
            if (sagaMetadataCollection.TryFindByTypeName(targetSagaTypeString, out var targetSagaMetaData))
            {
                if (targetSagaMetaData.SagaType != currentSagaMetadata.SagaType)
                {
                    //Message was intended for a different saga so no need to continue with this invocation
                    return;
                }
            }
            else
            {
                var targetSagaType = LoadSagaTypeFromHeader(targetSagaTypeString);

                if (targetSagaType == null)
                {
                    logger.Warn($"Saga headers indicated that the message was intended for {targetSagaTypeString} but that type isn't available. Will fallback to query persister for a saga instance of type {currentSagaMetadata.SagaType.FullName} and saga id {targetSagaId} instead");
                }
                else
                {
                    if (!sagaMetadataCollection.TryFind(targetSagaType, out targetSagaMetaData))
                    {
                        logger.Warn($"Saga headers indicated that the message was intended for {targetSagaType.FullName} but no metadata was found for that saga type. Will fallback to query persister for a saga instance of type {currentSagaMetadata.SagaType.FullName} and saga id {targetSagaId} instead");
                    }
                    else
                    {
                        if (targetSagaMetaData.SagaType != currentSagaMetadata.SagaType)
                        {
                            //Message was intended for a different saga so no need to continue with this invocation
                            return;
                        }
                    }
                }
            }
        }

        var sagaInstanceState = new ActiveSagaInstance(saga, currentSagaMetadata, () => DateTimeOffset.UtcNow);

        //so that other behaviors can access the saga
        context.Extensions.Set(sagaInstanceState);

        var sagaFetchStart = Stopwatch.GetTimestamp();
        IContainSagaData loadedEntity;
        try
        {
            loadedEntity = await TryLoadSagaEntity(currentSagaMetadata, context).ConfigureAwait(false);
            pipelineMetrics.RecordSagaFetchTime(context, Stopwatch.GetElapsedTime(sagaFetchStart), currentSagaMetadata.SagaType.FullName!);
        }
#pragma warning disable PS0019
        catch (Exception ex)
#pragma warning restore PS0019
        {
            pipelineMetrics.RecordSagaFetchTime(context, Stopwatch.GetElapsedTime(sagaFetchStart), currentSagaMetadata.SagaType.FullName!, error: ex);
            throw;
        }

        if (loadedEntity == null)
        {
            if (IsMessageAllowedToStartTheSaga(context, currentSagaMetadata))
            {
                sagaInstanceState.AttachNewEntity(CreateNewSagaEntity(currentSagaMetadata, context));
            }
            else
            {
                if (!context.Headers.ContainsKey(Headers.SagaId))
                {
                    _ = GetSagaFinder(currentSagaMetadata, context) ?? throw new Exception($"Message type {context.MessageBeingHandled.GetType().Name} is handled by saga {currentSagaMetadata.SagaType.Name}, but the saga does not contain a property mapping or custom saga finder to map the message to saga data. Consider adding a mapping in the saga's {nameof(Saga.ConfigureHowToFindSaga)} method.");
                }

                sagaInstanceState.MarkAsNotFound();
            }
        }
        else
        {
            sagaInstanceState.AttachExistingEntity(loadedEntity);
        }

        Activity.Current?.AddTag(ActivityTags.HandlerSagaId, sagaInstanceState.SagaId);

        var preparation = await timeouts.Prepare(currentSagaMetadata, saga, context, isTimeoutMessage, sagaInstanceState.NotFound, sagaInstanceState.IsNew).ConfigureAwait(false);
        if (preparation.Skip)
        {
            return;
        }

        var timeoutSession = preparation.Session;

        await next(context).ConfigureAwait(false);

        if (sagaInstanceState.NotFound)
        {
            //we don't invoke not found handlers for timeouts
            if (isTimeoutMessage)
            {
                logger.InfoFormat("No saga found for timeout message {0}, ignoring since the saga has been marked as complete before the timeout fired", context.MessageId);
            }
            else
            {
                logger.InfoFormat("Could not find a started saga of '{0}' for message type '{1}'.", currentSagaMetadata.SagaType.FullName, context.MessageBeingHandled.GetType().FullName);

                await currentSagaMetadata.NotFoundHandler.Invoke(serviceProvider, context.MessageBeingHandled, context).ConfigureAwait(false);
            }

            return;
        }

        if (saga.Completed)
        {
            if (!sagaInstanceState.IsNew)
            {
                if (timeoutSession is not null)
                {
                    await timeoutSession.MarkFiredBeforeComplete(saga.Entity.Id, context.CancellationToken).ConfigureAwait(false);
                }

                await persister.Complete(saga.Entity, context.SynchronizedStorageSession, context.Extensions, context.CancellationToken).ConfigureAwait(false);

                if (timeoutSession is not null)
                {
                    await timeouts.Reporter.ReportChanges(context, currentSagaMetadata, saga.Entity, timeoutSession.Changes).ConfigureAwait(false);
                    await timeouts.Reporter.ReportSagaCompleted(context, currentSagaMetadata, saga.Entity).ConfigureAwait(false);
                }
            }

            logger.DebugFormat("Saga: '{0}' with Id: '{1}' has completed.", sagaInstanceState.Metadata.Name, saga.Entity.Id);

            sagaInstanceState.Completed();
        }
        else
        {
            sagaInstanceState.ValidateChanges();

            if (sagaInstanceState.IsNew)
            {
                var sagaCorrelationProperty = SagaCorrelationProperty.None;

                if (currentSagaMetadata.TryGetCorrelationProperty(out var propertyMetadata))
                {
                    sagaCorrelationProperty = new SagaCorrelationProperty(propertyMetadata.Name, propertyMetadata.Accessor.AccessFrom(sagaInstanceState.Instance.Entity));
                }

                await persister.Save(saga.Entity, sagaCorrelationProperty, context.SynchronizedStorageSession, context.Extensions, context.CancellationToken).ConfigureAwait(false);
            }
            else
            {
                await persister.Update(saga.Entity, context.SynchronizedStorageSession, context.Extensions, context.CancellationToken).ConfigureAwait(false);
            }

            if (timeoutSession is not null)
            {
                var toDispatch = await timeoutSession.Apply(saga.Entity.Id, context.CancellationToken).ConfigureAwait(false);
                foreach (var timeout in toDispatch)
                {
                    await SagaTimeoutMessageDispatcher.Dispatch(context, timeout).ConfigureAwait(false);
                }

                await timeouts.Reporter.ReportChanges(context, currentSagaMetadata, saga.Entity, timeoutSession.Changes).ConfigureAwait(false);
            }

            sagaInstanceState.Updated();
        }
    }

    // Synchronous because ILLink does not reliably remove guarded branches inside async state machines.
    internal static Type LoadSagaTypeFromHeader(string sagaTypeName)
    {
        if (RuntimeEnvironment.IsReflectionEnabled)
        {
            return LoadSagaType(sagaTypeName);
        }

        return null;
    }

    [RequiresUnreferencedCode("Loading a saga type by name can find a type whose members were trimmed.")]
    static Type LoadSagaType(string sagaTypeName) => Type.GetType(sagaTypeName, false);

    static void RemoveSagaHeadersIfProcessingAEvent(IInvokeHandlerContext context)
    {
        // We need this for backwards compatibility because in v4.0.0 we still have this header being sent as part of the message even if MessageIntent == MessageIntentEnum.Publish
        if (context.Headers.TryGetValue(Headers.MessageIntent, out var messageIntentString))
        {
            if (Enum.TryParse(messageIntentString, true, out MessageIntent messageIntent) && messageIntent == MessageIntent.Publish)
            {
                context.Headers.Remove(Headers.SagaId);
                context.Headers.Remove(Headers.SagaType);
            }
        }
    }

    static bool IsMessageAllowedToStartTheSaga(IInvokeHandlerContext context, SagaMetadata sagaMetadata)
    {
        if (context.Headers.ContainsKey(Headers.SagaId) &&
            context.Headers.TryGetValue(Headers.SagaType, out var sagaType))
        {
            //we want to move away from the assembly fully qualified name since that will break if you move sagas
            //between assemblies. We use the FullName instead, which is enough to identify the saga.
            if (sagaType.StartsWith(sagaMetadata.Name))
            {
                //so now we have a saga id for this saga, and if we can't find it, we shouldn't start a new one
                return false;
            }
        }

        return context.MessageMetadata.MessageHierarchy.Any(messageType => sagaMetadata.IsMessageAllowedToStartTheSaga(messageType.FullName!));
    }

    static bool IsTimeoutMessage(Dictionary<string, string> headers)
    {
        if (headers.TryGetValue(Headers.IsSagaTimeoutMessage, out _))
        {
            return true;
        }

        if (!headers.TryGetValue(Headers.NServiceBusVersion, out var version))
        {
            return false;
        }

        if (!version.StartsWith("3."))
        {
            return false;
        }

        if (headers.TryGetValue(Headers.SagaId, out var sagaId))
        {
            if (string.IsNullOrEmpty(sagaId))
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        if (headers.TryGetValue("NServiceBus.Timeout.Expire", out var expire))
        {
            if (string.IsNullOrEmpty(expire))
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        headers[Headers.IsSagaTimeoutMessage] = bool.TrueString;
        return true;
    }

    Task<IContainSagaData> TryLoadSagaEntity(SagaMetadata metadata, IInvokeHandlerContext context)
    {
        if (context.Headers.TryGetValue(Headers.SagaId, out var sagaId) && !string.IsNullOrEmpty(sagaId))
        {
            return metadata.Loader.Load(persister, sagaId, context.SynchronizedStorageSession, context.Extensions, context.CancellationToken);
        }

        var finderDefinition = GetSagaFinder(metadata, context);

        //check if we could find a finder
        if (finderDefinition == null)
        {
            return DefaultSagaDataCompletedTask;
        }

        return finderDefinition.SagaFinder.Find(context.Builder, context.SynchronizedStorageSession, context.Extensions, context.MessageBeingHandled, context.MessageHeaders, context.CancellationToken);
    }

    static SagaFinderDefinition GetSagaFinder(SagaMetadata metadata, IInvokeHandlerContext context)
    {
        foreach (var messageType in context.MessageMetadata.MessageHierarchy)
        {
            if (metadata.TryGetFinder(messageType.FullName, out var finderDefinition))
            {
                return finderDefinition;
            }
        }

        return null;
    }

    IContainSagaData CreateNewSagaEntity(SagaMetadata metadata, IInvokeHandlerContext context)
    {
        var sagaEntityType = metadata.SagaEntityType;

        var sagaEntity = metadata.SagaDataFactory();

        sagaEntity.OriginalMessageId = context.MessageId;

        if (context.Headers.TryGetValue(Headers.ReplyToAddress, out var replyToAddress))
        {
            sagaEntity.Originator = replyToAddress;
        }
        var lookupValues = context.Extensions.GetOrCreate<SagaLookupValues>();

        SagaCorrelationProperty correlationProperty;

        if (lookupValues.TryGet(sagaEntityType, out var value) && metadata.TryGetCorrelationProperty(out var propertyMetadata))
        {
            propertyMetadata.Accessor.WriteTo(sagaEntity, value);

            correlationProperty = new SagaCorrelationProperty(propertyMetadata.Name, value);
        }
        else
        {
            correlationProperty = SagaCorrelationProperty.None;
        }

        var sagaIdGeneratorContext = new SagaIdGeneratorContext(correlationProperty, metadata, context.Extensions);

        sagaEntity.Id = sagaIdGenerator.Generate(sagaIdGeneratorContext);

        return sagaEntity;
    }

    static readonly Task<IContainSagaData> DefaultSagaDataCompletedTask = Task.FromResult(default(IContainSagaData));
    static readonly ILog logger = LogManager.GetLogger<SagaPersistenceBehavior>();
}