namespace NServiceBus.Unicast;

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Particular.Obsoletes;
using Pipeline;

/// <summary>
/// Maintains the message handlers for this endpoint.
/// </summary>
public class MessageHandlerRegistry
{
    /// <summary>
    /// Gets the list of message handlers for the given message type.
    /// </summary>
    public List<MessageHandler> GetHandlersFor(Type messageType)
    {
        ArgumentNullException.ThrowIfNull(messageType);

        var messageHandlers = new List<MessageHandler>();
        foreach (var handlersAndMessages in messageHandlerFactories)
        {
            foreach (var handlerFactory in handlersAndMessages.Value)
            {
                if (handlerFactory.MessageType.IsAssignableFrom(messageType))
                {
                    messageHandlers.Add(handlerFactory.Create());
                }
            }
        }

        return messageHandlers;
    }

    /// <summary>
    /// Gets the handlers for an incoming message, including the infrastructure handlers of Core. A message type that an infrastructure handler
    /// handles is not passed to user handlers, so catch-all user handlers do not see control messages.
    /// </summary>
    internal List<MessageHandler> GetHandlersForIncomingMessage(Type messageType)
    {
        if (infrastructureHandlerFactories.TryGetValue(messageType, out var infrastructureFactories))
        {
            return [.. infrastructureFactories.Select(f => f.Create())];
        }

        return GetHandlersFor(messageType);
    }

    /// <summary>
    /// Registers a handler that is part of Core. It is not listed by <see cref="GetHandlersFor"/> or <see cref="GetMessageTypes"/>, so it does not show up
    /// in diagnostics or auto-subscription, and <see cref="MessageHandler.IsInfrastructureHandler"/> is true.
    /// </summary>
    internal void AddInfrastructureHandler<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Handler)] THandler, TMessage>() where THandler : class, IHandleMessages<TMessage>
    {
        if (!infrastructureHandlerFactories.TryGetValue(typeof(TMessage), out var factories))
        {
            infrastructureHandlerFactories[typeof(TMessage)] = factories = [];
        }

        if (factories.Exists(f => f is InfrastructureHandlerFactory<THandler, TMessage>))
        {
            return;
        }

        factories.Add(new InfrastructureHandlerFactory<THandler, TMessage>());
    }

    /// <summary>
    /// Lists all message type for which we have handlers.
    /// </summary>
    /// <remarks>This method should not be called on a hot path.</remarks>
    public IEnumerable<Type> GetMessageTypes() =>
        (from messagesBeingHandled in messageHandlerFactories.Values
         from typeHandled in messagesBeingHandled
         let messageType = typeHandled.MessageType
         select messageType).Distinct();

    /// <summary>
    /// Registers the given potential handler type.
    /// </summary>
    [ObsoleteMetadata(ReplacementTypeOrMember = "AddHandler<THandler>()",
        TreatAsErrorFromVersion = "11",
        RemoveInVersion = "12")]
    [Obsolete("Use 'AddHandler<THandler>()' instead. Will be treated as an error from version 11.0.0. Will be removed in version 12.0.0.", false)]
    [RequiresDynamicCode(DynamicCodeMessage)]
    [RequiresUnreferencedCode(TrimmingMessage)]
    public void RegisterHandler(Type handlerType) => AddHandlerWithReflection(handlerType);

    /// <summary>
    /// Registers the handler type.
    /// </summary>
    [RequiresDynamicCode(DynamicCodeMessage)]
    [RequiresUnreferencedCode(TrimmingMessage)]
    public void AddHandler<THandler>()
    {
        var handlerType = typeof(THandler);

        if (handlerType.IsAbstract)
        {
            return;
        }

        if (!typeof(IHandleMessages).IsAssignableFrom(handlerType))
        {
            throw new ArgumentException(
                $"Type '{handlerType.FullName}' does not implement {nameof(IHandleMessages)} and cannot be registered via the reflection-based AddHandler<THandler>() path. " +
                "Convention-based handlers require source generation/interception.",
                nameof(THandler));
        }

        foreach (var interfaceType in handlerType.GetInterfaces())
        {
            if (!interfaceType.IsGenericType)
            {
                continue;
            }

            var genericTypeDefinition = interfaceType.GetGenericTypeDefinition();
            var messageType = interfaceType.GetGenericArguments()[0];
            if (genericTypeDefinition == typeof(IHandleMessages<>))
            {
                _ = AddMessageHandlerForMessageMethod.InvokeGeneric(this, [handlerType, messageType]);
            }

            if (genericTypeDefinition == typeof(IHandleTimeouts<>))
            {
                _ = AddTimeoutHandlerForMessageMethod.InvokeGeneric(this, [handlerType, messageType]);
            }
        }
    }

    /// <summary>
    /// Add a handler for a specific message type. Should only be called by a source generator.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AddMessageHandlerForMessage<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Handler)] THandler, TMessage>() where THandler : class, IHandleMessages<TMessage>
        => AddMessageHandlerForMessage<THandler, TMessage, THandler>();

    /// <summary>
    /// Add a handler for a specific message type using an explicit original handler identity for deduplication. Should only be called by a source generator.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AddMessageHandlerForMessage<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Handler)] THandlerAdapter, TMessage, THandler>() where THandlerAdapter : class, IHandleMessages<TMessage>
    {
        // We are keeping a small deduplication set to avoid registering the same handler+message combination multiple times
        // and are using a factory to avoid allocation the IMessageHandlerFactory unless it's needed since it can be expensive
        if (!deduplicationSet.Add(HandlerAndMessage.New<THandler, TMessage>()))
        {
            return;
        }

        var handlerFactories = GetOrCreate<THandler>();
        handlerFactories.Add(new MessageHandlerFactory<THandlerAdapter, TMessage, THandler>());
    }

    /// <summary>
    /// Add a handler for a specific timeout type. Should only be called by a source generator.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void AddTimeoutHandlerForMessage<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Handler)] THandler, TMessage>() where THandler : class, IHandleTimeouts<TMessage>
    {
        // We are keeping a small deduplication set to avoid registering the same handler+message combination multiple times
        // and are using a factory to avoid allocation the IMessageHandlerFactory unless it's needed since it can be expensive
        if (!deduplicationSet.Add(HandlerAndMessage.New<THandler, TMessage>(isTimeoutHandler: true)))
        {
            return;
        }

        var handlerFactories = GetOrCreate<THandler>();
        handlerFactories.Add(new TimeoutHandlerFactory<THandler, TMessage>());
    }

    List<IMessageHandlerFactory> GetOrCreate<THandler>()
    {
        if (!messageHandlerFactories.TryGetValue(typeof(THandler), out var handlerFactories))
        {
            messageHandlerFactories[typeof(THandler)] = handlerFactories = [];
        }

        return handlerFactories;
    }

    /// <summary>
    /// Add handlers from types scanned at runtime.
    /// </summary>
    /// <param name="orderedTypes">Scanned types, with "load handlers first" types ordered first.</param>
    [RequiresDynamicCode(DynamicCodeMessage)]
    [RequiresUnreferencedCode(TrimmingMessage)]
    public void AddScannedHandlers(IEnumerable<Type> orderedTypes)
    {
        foreach (var type in orderedTypes.Where(IsMessageHandler))
        {
            AddHandlerWithReflection(type);
        }
    }

    internal static bool IsMessageHandler([DynamicallyAccessedMembers(DynamicMemberTypeAccess.Handler)] Type type)
    {
        if (type.IsAbstract || type.IsGenericTypeDefinition)
        {
            return false;
        }

        return type.GetInterfaces()
            .Where(@interface => @interface.IsGenericType)
            .Select(@interface => @interface.GetGenericTypeDefinition())
            .Any(genericTypeDef => genericTypeDef == IHandleMessagesType);
    }

    /// <summary>
    /// Clears the cache.
    /// </summary>
    public void Clear()
    {
        messageHandlerFactories.Clear();
        infrastructureHandlerFactories.Clear();
        deduplicationSet.Clear();
    }

    [RequiresDynamicCode(DynamicCodeMessage)]
    [RequiresUnreferencedCode(TrimmingMessage)]
    void AddHandlerWithReflection(Type handlerType) =>
        AddHandlerWithReflectionMethod.InvokeGeneric(this, [handlerType]);

    static readonly MethodInfo AddHandlerWithReflectionMethod = GetAddHandlerWithReflectionMethod();

    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026",
        Justification = "The returned method is only invoked on code paths that are annotated with RequiresUnreferencedCode")]
    [UnconditionalSuppressMessage("AOT", "IL3050",
        Justification = "The returned method is only invoked on code paths that are annotated with RequiresDynamicCode")]
    static MethodInfo GetAddHandlerWithReflectionMethod() => typeof(MessageHandlerRegistry)
        .GetMethod(nameof(AddHandler), BindingFlags.Public | BindingFlags.Instance, []) ?? throw new MissingMethodException(nameof(AddHandler));

    static readonly MethodInfo AddMessageHandlerForMessageMethod = typeof(MessageHandlerRegistry)
        .GetMethod(nameof(AddMessageHandlerForMessage), 2, BindingFlags.Public | BindingFlags.Instance, null, [], null)
        ?? throw new MissingMethodException(nameof(AddMessageHandlerForMessage));

    static readonly MethodInfo AddTimeoutHandlerForMessageMethod = typeof(MessageHandlerRegistry)
        .GetMethod(nameof(AddTimeoutHandlerForMessage), 2, BindingFlags.Public | BindingFlags.Instance, null, [], null)
        ?? throw new MissingMethodException(nameof(AddTimeoutHandlerForMessage));

    readonly Dictionary<Type, List<IMessageHandlerFactory>> messageHandlerFactories = [];
    readonly Dictionary<Type, List<IMessageHandlerFactory>> infrastructureHandlerFactories = [];
    readonly HashSet<HandlerAndMessage> deduplicationSet = [];
    static readonly Type IHandleMessagesType = typeof(IHandleMessages<>);

    internal const string TrimmingMessage = "Registering handlers using assembly scanning is not supported in trimming scenarios.";
    internal const string DynamicCodeMessage = "Registering handlers using assembly scanning relies on dynamic code generation which is not available with Ahead of Time compilation.";

    readonly record struct HandlerAndMessage(Type HandlerType, Type MessageType, bool IsTimeoutHandler)
    {
        public static HandlerAndMessage New<THandler, TMessage>(bool isTimeoutHandler = false) =>
            new(HandlerType: typeof(THandler), MessageType: typeof(TMessage), IsTimeoutHandler: isTimeoutHandler);
    }

    interface IMessageHandlerFactory
    {
        Type MessageType { get; }
        MessageHandler Create();
    }

    // Be cautious when renaming this class because it is used in Core acceptance tests to verify it is hidden from the stack traces
    sealed class TimeoutHandlerFactory<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Handler)] THandler, TMessage> : IMessageHandlerFactory
        where THandler : class
    {
        public Type MessageType { get; } = typeof(TMessage);

        public MessageHandler Create() =>
            new MessageHandlerInvoker<IHandleTimeouts<TMessage>, TMessage>(
                static provider => handlerFactory(provider, []),
                InvokeTimeout, // This needs to stay a method group to wipe it out from the stack trace
                isTimeoutHandler: true)
            {
                HandlerType = typeof(THandler)
            };

        [DebuggerNonUserCode]
        [DebuggerStepThrough]
        [StackTraceHidden]
        static Task InvokeTimeout(IHandleTimeouts<TMessage> handler, TMessage message, IMessageHandlerContext handlerContext) => handler.Timeout(message, handlerContext);

        static readonly ObjectFactory<THandler> factory = ActivatorUtilities.CreateFactory<THandler>([]);

        static readonly ObjectFactory<IHandleTimeouts<TMessage>> handlerFactory =
            // SAFETY: Registration validated THandler implements IHandleTimeouts<TMessage>; retype skips the interface cast.
            static (sp, args) => Unsafe.As<IHandleTimeouts<TMessage>>(factory(sp, args));
    }

    // Be cautious when renaming this class because it is used in Core acceptance tests to verify it is hidden from the stack traces
    sealed class MessageHandlerFactory<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Handler)] THandler, TMessage, TOriginalHandler> : IMessageHandlerFactory
        where THandler : class
    {
        public Type MessageType { get; } = typeof(TMessage);

        public MessageHandler Create() =>
            new MessageHandlerInvoker<IHandleMessages<TMessage>, TMessage>(
                static provider => handlerFactory(provider, []),
                InvokeHandler, // This needs to stay a method group to wipe it out from the stack trace
                isTimeoutHandler: false)
            {
                HandlerType = typeof(TOriginalHandler)
            };

        [DebuggerNonUserCode]
        [DebuggerStepThrough]
        [StackTraceHidden]
        static Task InvokeHandler(IHandleMessages<TMessage> handler, TMessage message, IMessageHandlerContext handlerContext) => handler.Handle(message, handlerContext);

        static readonly ObjectFactory<THandler> factory = ActivatorUtilities.CreateFactory<THandler>([]);

        static readonly ObjectFactory<IHandleMessages<TMessage>> handlerFactory =
            // SAFETY: Registration validated THandler implements IHandleMessages<TMessage>; retype skips the interface cast.
            static (sp, args) => Unsafe.As<IHandleMessages<TMessage>>(factory(sp, args));
    }

    sealed class InfrastructureHandlerFactory<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Handler)] THandler, TMessage> : IMessageHandlerFactory
        where THandler : class, IHandleMessages<TMessage>
    {
        public Type MessageType { get; } = typeof(TMessage);

        public MessageHandler Create()
        {
            var handler = inner.Create();
            handler.IsInfrastructureHandler = true;
            return handler;
        }

        readonly MessageHandlerFactory<THandler, TMessage, THandler> inner = new();
    }
}
