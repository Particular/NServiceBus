namespace NServiceBus.Unicast.Messages;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Logging;
using NServiceBus;
using Support;

/// <summary>
/// Cache of message metadata.
/// </summary>
/// <remarks>
/// Create a new <see cref="MessageMetadataRegistry"/> instance.
/// </remarks>
public partial class MessageMetadataRegistry
{
    /// <summary>
    /// Creates a new instance of <see cref="MessageMetadataRegistry"/>.
    /// </summary>
    public MessageMetadataRegistry()
    {
    }

    /// <summary>
    /// Initializes the registry which makes it fully functional. When the registry is not initialized only the <see cref="RegisterMessageTypeWithHierarchy"/> and <see cref="RegisterMessageType"/> methods can be called.
    /// </summary>
    /// <param name="isMessageType">The function delegate indicating whether a specific type is a message type.</param>
    /// <param name="allowDynamicTypeLoading">When set to <c>true</c> and the <c>NServiceBus.IsReflectionEnabled</c> feature switch
    /// is enabled, <see cref="GetMessageMetadata(string)"/> attempts to load types for unknown message type identifiers by using
    /// <see cref="Type.GetType(string)"/>; otherwise it makes no attempt to load types at runtime and all types must be
    /// registered beforehand. The setting does not affect <see cref="GetRoutingType"/>.</param>
    /// <exception cref="Exception">Thrown when the <c>NServiceBus.IsReflectionEnabled</c> feature switch is disabled and a message type
    /// was registered without its hierarchy.</exception>
    public void Initialize(Func<Type, bool> isMessageType, bool allowDynamicTypeLoading)
    {
        ArgumentNullException.ThrowIfNull(isMessageType);

        this.isMessageType = isMessageType;
        this.allowDynamicTypeLoading = allowDynamicTypeLoading;

        foreach (var registration in preRegisteredMessagesWithHierarchy)
        {
            if (isMessageType(registration.MessageType))
            {
                RegisterMessageTypeWithHierarchyCore(registration.MessageType, registration.Hierarchy);
            }
        }
        preRegisteredMessagesWithHierarchy.Clear();

        foreach (var messageType in preRegisteredMessageTypes)
        {
            if (isMessageType(messageType))
            {
                _ = RegisterMessageTypeCore(messageType);
            }
        }
        preRegisteredMessageTypes.Clear();

        initialized = true;
    }

    /// <summary>
    /// Retrieves the <see cref="MessageMetadata" /> for the specified type.
    /// </summary>
    /// <param name="messageType">The message type to retrieve metadata for.</param>
    /// <returns>The <see cref="MessageMetadata" /> for the specified type.</returns>
    /// <exception cref="Exception">Thrown when <paramref name="messageType"/> is not a message type, or when it is not registered
    /// and the <c>NServiceBus.IsReflectionEnabled</c> feature switch is disabled, so its hierarchy cannot be inferred.</exception>
    public MessageMetadata GetMessageMetadata(Type messageType)
    {
        ArgumentNullException.ThrowIfNull(messageType);
        AssertIsInitialized();

        if (messages.TryGetValue(messageType.TypeHandle, out var metadata))
        {
            return metadata;
        }

        if (isMessageType(messageType))
        {
            return RegisterMessageTypeCore(messageType);
        }

        var message = $"Could not find metadata for '{messageType.FullName}'.{Environment.NewLine}Ensure the following:{Environment.NewLine}1. '{messageType.FullName}' is included in initial scanning. {Environment.NewLine}2. '{messageType.FullName}' implements either 'IMessage', 'IEvent' or 'ICommand' or alternatively, if you don't want to implement an interface, you can use 'Unobtrusive Mode'.";
        throw new Exception(message);
    }

    /// <summary>
    /// Retrieves the <see cref="MessageMetadata" /> for the message identifier.
    /// </summary>
    /// <param name="messageTypeIdentifier">The message identifier to retrieve metadata for.</param>
    /// <returns>The <see cref="MessageMetadata" /> for the specified type.</returns>
    public MessageMetadata GetMessageMetadata(string messageTypeIdentifier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageTypeIdentifier);
        AssertIsInitialized();

        var cacheHit = cachedTypes.TryGetValue(messageTypeIdentifier, out var messageType);

        if (!cacheHit)
        {
            if (RuntimeEnvironment.IsReflectionEnabled)
            {
                messageType = GetType(messageTypeIdentifier);
            }

            if (messageType == null)
            {
                var messageTypeFullName = AssemblyQualifiedNameParser.GetMessageTypeNameWithoutAssembly(messageTypeIdentifier);
                foreach (var item in messages.Values)
                {
                    var typeFullName = item.MessageType.FullName.AsSpan();
                    if (typeFullName.SequenceEqual(messageTypeIdentifier) || typeFullName.SequenceEqual(messageTypeFullName))
                    {
                        if (Logger.IsDebugEnabled)
                        {
                            Logger.DebugFormat("Message type: '{0}' was mapped to '{1}'", messageTypeIdentifier, item.MessageType.AssemblyQualifiedName);
                        }

                        cachedTypes[messageTypeIdentifier] = item.MessageType;
                        return item;
                    }
                }

                if (Logger.IsDebugEnabled)
                {
                    Logger.DebugFormat("Message type: '{0}' No match on known messages", messageTypeIdentifier);
                }
            }

            cachedTypes[messageTypeIdentifier] = messageType;
        }

        if (messageType == null)
        {
            return null;
        }

        if (messages.TryGetValue(messageType.TypeHandle, out var metadata))
        {
            return metadata;
        }

        if (isMessageType(messageType))
        {
            if (RuntimeEnvironment.IsReflectionEnabled)
            {
                return RegisterMessageTypeCore(messageType);
            }

            Logger.WarnFormat("Message header '{0}' was mapped to type '{1}' but that type was not found in the message registry. NServiceBus's reflection-based features are disabled, so register the message type with its hierarchy: call 'AddMessageType<TMessage>()' in code that the NServiceBus source generator intercepts, or call 'RegisterMessageTypeWithHierarchy'. ", messageTypeIdentifier, messageType.FullName);
            return null;
        }

        Logger.WarnFormat("Message header '{0}' was mapped to type '{1}' but that type was not found in the message registry, ensure the same message registration conventions are used in all endpoints, especially if using unobtrusive mode. ", messageType, messageType.FullName);
        return null;
    }

    /// <summary>
    /// Retrieves all known messages <see cref="MessageMetadata" />.
    /// </summary>
    /// <returns>An array of <see cref="MessageMetadata" /> for all known message.</returns>
    public MessageMetadata[] GetAllMessages()
    {
        AssertIsInitialized();

        return [.. messages.Values];
    }

    /// <summary>
    /// Registers the potential message type with the parent hierarchy.
    /// </summary>
    /// <param name="messageType">The potential message type that is checked against the convention when the registry is initialized.</param>
    /// <param name="parentMessages">The potential parent message hierarchy that is checked against the convention when the registry is initialized.</param>
    public void RegisterMessageTypeWithHierarchy([DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] Type messageType, IEnumerable<Type> parentMessages)
    {
        if (!initialized)
        {
            preRegisteredMessagesWithHierarchy.Add(new PreRegisteredHierarchy(messageType, parentMessages));
        }
        else
        {
            if (isMessageType(messageType))
            {
                RegisterMessageTypeWithHierarchyCore(messageType, parentMessages);
            }
        }
    }

    internal void RegisterMessageTypesBypassingChecks(IEnumerable<Type> messageTypes)
    {
        foreach (var messageType in messageTypes)
        {
            RegisterMessageTypeCore(messageType);
        }
    }

    /// <summary>
    /// Attempts to retrieve the <see cref="MessageMetadata" /> for the specified type from the already registered metadata cache without
    /// performing any runtime resolution or registration.
    /// </summary>
    /// <param name="messageType">The message type to retrieve metadata for.</param>
    /// <param name="metadata">The <see cref="MessageMetadata" /> when the type is registered; otherwise <c>null</c>.</param>
    /// <returns><c>true</c> when the type is already registered, otherwise <c>false</c>.</returns>
    internal bool TryGetMessageMetadata(Type messageType, out MessageMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(messageType);
        AssertIsInitialized();

        return messages.TryGetValue(messageType.TypeHandle, out metadata);
    }

    /// <summary>
    /// Attempts to retrieve the <see cref="MessageMetadata" /> for the message identifier from the already registered metadata cache without
    /// performing any runtime type resolution, registration, or logging.
    /// </summary>
    /// <param name="messageTypeIdentifier">The message identifier to retrieve metadata for.</param>
    /// <param name="metadata">The <see cref="MessageMetadata" /> when the identifier is registered; otherwise <c>null</c>.</param>
    /// <returns><c>true</c> when the identifier is already registered, otherwise <c>false</c>.</returns>
    internal bool TryGetMessageMetadata(string messageTypeIdentifier, out MessageMetadata metadata)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageTypeIdentifier);
        AssertIsInitialized();

        // cachedTypes can hold a null entry for identifiers that failed to resolve (see GetMessageMetadata(string));
        // treat those negative entries as a cache miss instead of dereferencing them.
        if (cachedTypes.TryGetValue(messageTypeIdentifier, out var messageType) &&
            messageType is not null &&
            messages.TryGetValue(messageType.TypeHandle, out metadata))
        {
            return true;
        }

        metadata = null!;
        return false;
    }

    /// <summary>
    /// Resolves the type name stored with a multicast operation to the event type to route.
    /// </summary>
    /// <remarks>
    /// A type registered with its hierarchy is preferred. When no registered type matches uniquely, the type is loaded by name
    /// if the <c>NServiceBus.IsReflectionEnabled</c> feature switch is enabled.
    /// </remarks>
    /// <param name="messageTypeIdentifier">The assembly-qualified or full name of the event type. An assembly-qualified name matches a registered type with the same full name and assembly name, regardless of version.</param>
    /// <returns>The event type. For a registered type, the interfaces are preserved.</returns>
    /// <exception cref="TypeLoadException">Thrown when no registered type matches uniquely and the <c>NServiceBus.IsReflectionEnabled</c> feature switch is disabled.
    /// When the switch is enabled, the exceptions of <see cref="Type.GetType(string, bool)"/> propagate, for example when the assembly is missing.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the registry is not initialized.</exception>
    [return: DynamicallyAccessedMembers(DynamicMemberTypeAccess.MessageRouting)]
    public Type GetRoutingType(string messageTypeIdentifier)
    {
        AssertIsInitialized();

        var registeredType = GetRegisteredRoutingType(messageTypeIdentifier);
        if (registeredType is not null)
        {
            return registeredType;
        }

        if (!RuntimeEnvironment.IsReflectionEnabled)
        {
            throw new TypeLoadException($"Could not resolve the event type '{messageTypeIdentifier}' of a stored outbox operation because NServiceBus's reflection-based features are disabled. Register the event type with its hierarchy: call 'AddMessageType<TMessage>()' in code that the NServiceBus source generator intercepts, or call 'RegisterMessageTypeWithHierarchy'.");
        }

        return LoadRoutingType(messageTypeIdentifier);
    }

    /// <summary>
    /// Resolves a message type identifier to a type registered with its hierarchy, without loading types at runtime.
    /// </summary>
    /// <param name="messageTypeIdentifier">The assembly-qualified or full name of the message type. An assembly-qualified name matches a type with the same full name and assembly name, regardless of version.</param>
    /// <returns>The registered type, or <c>null</c> when no type, or more than one type, matches.</returns>
    [return: DynamicallyAccessedMembers(DynamicMemberTypeAccess.MessageRouting)]
    internal Type GetRegisteredRoutingType(string messageTypeIdentifier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageTypeIdentifier);

        // An ambiguous entry has no type, so an exact hit on it returns null.
        if (routingTypes.TryGetValue(messageTypeIdentifier, out var routingType))
        {
            return routingType.Type;
        }

        var messageTypeFullName = AssemblyQualifiedNameParser.GetRegisteredTypeNameWithoutAssembly(messageTypeIdentifier);
        var assemblyName = AssemblyQualifiedNameParser.GetAssemblyName(messageTypeIdentifier.AsSpan(messageTypeFullName.Length));

        RoutingType? match = null;
        foreach (var entry in routingTypes)
        {
            var candidate = entry.Value;
            var (candidateFullName, candidateAssemblyName) = candidate.Type is { } candidateType
                ? (candidateType.FullName, candidateType.Assembly.GetName().Name)
                : (candidate.AmbiguousFullName, candidate.AmbiguousAssemblyName);

            if (!candidateFullName.AsSpan().SequenceEqual(messageTypeFullName) ||
                (!assemblyName.IsEmpty && !candidateAssemblyName.AsSpan().SequenceEqual(assemblyName)))
            {
                continue;
            }

            if (match.HasValue || candidate.Type is null)
            {
                return null;
            }

            match = candidate;
        }

        return match?.Type;
    }

    // Copies of an assembly in different load contexts have distinct types with the same assembly-qualified name.
    void AddRoutingType([DynamicallyAccessedMembers(DynamicMemberTypeAccess.MessageRouting)] Type messageType, string assemblyQualifiedName)
    {
        var routingType = new RoutingType { Type = messageType };
        while (!routingTypes.TryAdd(assemblyQualifiedName, routingType))
        {
            if (!routingTypes.TryGetValue(assemblyQualifiedName, out var existing))
            {
                continue;
            }

            if (existing.Type is null || existing.Type == messageType)
            {
                return;
            }

            // The colliding types share their full name and assembly name, so the marker keeps them for version-tolerant lookups.
            var ambiguous = new RoutingType { AmbiguousFullName = messageType.FullName, AmbiguousAssemblyName = messageType.Assembly.GetName().Name };
            if (routingTypes.TryUpdate(assemblyQualifiedName, ambiguous, existing))
            {
                return;
            }
        }
    }

    void RegisterMessageTypeWithHierarchyCore([DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] Type messageType, IEnumerable<Type> parentMessages)
    {
        if (messageType.AssemblyQualifiedName is { } assemblyQualifiedName)
        {
            AddRoutingType(messageType, assemblyQualifiedName);
        }

        if (messages.ContainsKey(messageType.TypeHandle))
        {
            return;
        }

        LogGenericMessageTypeWarning(messageType);

        var metadata = new MessageMetadata(messageType, [messageType, .. parentMessages.Where(isMessageType)]);

        messages[messageType.TypeHandle] = metadata;
        cachedTypes.TryAdd(messageType.AssemblyQualifiedName, messageType);
    }

    MessageMetadata RegisterMessageTypeCore(Type messageType)
    {
        if (messages.TryGetValue(messageType.TypeHandle, out var metadata))
        {
            return metadata;
        }

        // The guard lives here so bare registrations are also rejected during Initialize.
        if (!RuntimeEnvironment.IsReflectionEnabled)
        {
            throw CreateMissingHierarchyException(messageType);
        }

        LogGenericMessageTypeWarning(messageType);

        metadata = CreateMetadataWithRuntimeHierarchy(messageType);

        messages[messageType.TypeHandle] = metadata;
        cachedTypes.TryAdd(messageType.AssemblyQualifiedName, messageType);

        return metadata;
    }

    static Exception CreateMissingHierarchyException(Type messageType) =>
        new($"Could not find metadata for '{messageType.FullName}' because NServiceBus's reflection-based features are disabled, which is the default for trimmed and Native AOT applications. NServiceBus cannot infer the message hierarchy at runtime.{Environment.NewLine}Ensure one of the following registration paths is used:{Environment.NewLine}1. Register the message type with its hierarchy before the endpoint starts: call 'AddMessageType<TMessage>()' in code that the NServiceBus source generator intercepts, or call 'RegisterMessageTypeWithHierarchy'.{Environment.NewLine}2. If '{messageType.FullName}' is handled by a handler or saga, register the handler or saga with 'AddHandler<T>()' or 'AddSaga<T>()' in code that the NServiceBus source generator intercepts.{Environment.NewLine}In either case, ensure '{messageType.FullName}' implements either 'IMessage', 'IEvent' or 'ICommand' or alternatively, if you don't want to implement an interface, you can use 'Unobtrusive Mode'.{Environment.NewLine}To enable NServiceBus's reflection-based features and accept the trim warnings they report at publish, set the 'NServiceBusReflectionEnabled' MSBuild property to 'true'.");

    static void LogGenericMessageTypeWarning(Type messageType)
    {
        if (messageType.IsGenericType)
        {
            // This is not an error because in most cases it will work, but it's still not supported should issues arise
            Logger.Debug($"Generic messages types are not supported. Consider converting '{messageType.AssemblyQualifiedName}' to a dedicated, simple type");
        }
    }

    void AssertIsInitialized()
    {
        if (!initialized)
        {
            throw new InvalidOperationException("The message metadata registry is not initialized, which indicates the registry was accessed before endpoint creation. In this state, message conventions and settings are not yet available, so the registry cannot give accurate information about message metadata.");
        }
    }

    bool initialized;
    readonly List<PreRegisteredHierarchy> preRegisteredMessagesWithHierarchy = [];
    readonly ConcurrentDictionary<string, RoutingType> routingTypes = new();
    readonly List<Type> preRegisteredMessageTypes = [];
    readonly ConcurrentDictionary<RuntimeTypeHandle, MessageMetadata> messages = new();
    readonly ConcurrentDictionary<string, Type> cachedTypes = new();
    Func<Type, bool> isMessageType;
    bool allowDynamicTypeLoading;

    static readonly ILog Logger = LogManager.GetLogger<MessageMetadataRegistry>();

    // These wrappers keep the type's annotation when it is stored in collections, where the linker would lose it.
    readonly record struct PreRegisteredHierarchy(
        [param: DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)][property: DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] Type MessageType,
        IEnumerable<Type> Hierarchy);

    // An entry without a type marks an assembly-qualified name that distinct types share.
    readonly record struct RoutingType(
        [param: DynamicallyAccessedMembers(DynamicMemberTypeAccess.MessageRouting)][property: DynamicallyAccessedMembers(DynamicMemberTypeAccess.MessageRouting)] Type Type,
        string AmbiguousFullName,
        string AmbiguousAssemblyName);
}