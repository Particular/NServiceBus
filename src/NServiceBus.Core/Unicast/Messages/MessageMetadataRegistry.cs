namespace NServiceBus.Unicast.Messages;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Logging;
using NServiceBus;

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
    /// <param name="allowDynamicTypeLoading">When set to <c>true</c> the metadata registry will attempt to dynamically
    /// load types by using <see cref="Type.GetType(string)"/>; otherwise no attempts will be made to load types
    /// at runtime and all types must be explicitly loaded beforehand.</param>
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
            if (!StrictRegisteredOnlyMode)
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
            if (StrictRegisteredOnlyMode)
            {
                Logger.WarnFormat("Message header '{0}' was mapped to type '{1}' but that type was not found in the message registry. Register the message type explicitly using 'AddMessageType<TMessage>()' when running with assembly scanning disabled in a trimmed application. ", messageTypeIdentifier, messageType.FullName);
                return null;
            }

            return RegisterMessageTypeCore(messageType);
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
    public void RegisterMessageTypeWithHierarchy([DynamicallyAccessedMembers(DynamicMemberTypeAccess.MessageRouting)] Type messageType, IEnumerable<Type> parentMessages)
    {
        if (!initialized)
        {
            preRegisteredMessagesWithHierarchy.Add(new PreRegisteredHierarchy { MessageType = messageType, Hierarchy = parentMessages });
        }
        else
        {
            if (isMessageType(messageType))
            {
                RegisterMessageTypeWithHierarchyCore(messageType, parentMessages);
            }
        }
    }

    /// <summary>
    /// Registers the potential message types.
    /// </summary>
    /// <param name="messageTypes">The potential message types are checked against the convention when the registry is initialized.</param>
    public void RegisterMessageTypes(IEnumerable<Type> messageTypes)
    {
        foreach (var messageType in messageTypes)
        {
            RegisterMessageType(messageType);
        }
    }

    internal void RegisterMessageTypesBypassingChecks(IEnumerable<Type> messageTypes)
    {
        foreach (var messageType in messageTypes)
        {
            RegisterMessageTypeCore(messageType);
        }
    }

    void RegisterMessageType(Type messageType)
    {
        if (!initialized)
        {
            preRegisteredMessageTypes.Add(messageType);
        }
        else
        {
            if (isMessageType(messageType))
            {
                _ = RegisterMessageTypeCore(messageType);
            }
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
    /// Resolves a message type identifier to a type registered with its hierarchy, without loading types at runtime.
    /// </summary>
    /// <param name="messageTypeIdentifier">The assembly-qualified or full name of the message type. An assembly-qualified name matches a type with the same full name and assembly name, regardless of version.</param>
    /// <returns>The registered type, or <c>null</c> when no type, or more than one type, matches.</returns>
    [return: DynamicallyAccessedMembers(DynamicMemberTypeAccess.MessageRouting)]
    internal Type GetRegisteredRoutingType(string messageTypeIdentifier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageTypeIdentifier);

        if (routingTypes.TryGetValue(messageTypeIdentifier, out var routingType))
        {
            return routingType.Type;
        }

        var messageTypeFullName = AssemblyQualifiedNameParser.GetMessageTypeNameWithoutAssembly(messageTypeIdentifier);
        var assemblyName = GetAssemblyName(messageTypeIdentifier.AsSpan(messageTypeFullName.Length));

        RoutingType? match = null;
        foreach (var entry in routingTypes)
        {
            var candidate = entry.Value;
            if (!candidate.Type.FullName.AsSpan().SequenceEqual(messageTypeFullName) ||
                (!assemblyName.IsEmpty && !candidate.Type.Assembly.GetName().Name.AsSpan().SequenceEqual(assemblyName)))
            {
                continue;
            }

            if (match.HasValue)
            {
                return null;
            }

            match = candidate;
        }

        return match?.Type;
    }

    static ReadOnlySpan<char> GetAssemblyName(ReadOnlySpan<char> assemblyPart)
    {
        assemblyPart = assemblyPart.TrimStart().TrimStart(',').TrimStart();
        var endOfName = assemblyPart.IndexOf(',');
        return (endOfName < 0 ? assemblyPart : assemblyPart[..endOfName]).TrimEnd();
    }

    void RegisterMessageTypeWithHierarchyCore([DynamicallyAccessedMembers(DynamicMemberTypeAccess.MessageRouting)] Type messageType, IEnumerable<Type> parentMessages)
    {
        if (messageType.AssemblyQualifiedName is { } assemblyQualifiedName)
        {
            routingTypes.TryAdd(assemblyQualifiedName, new RoutingType { Type = messageType });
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

        // Strict mode forbids runtime hierarchy inference and registration on cache misses. The guard lives here so
        // pre-initialization bare registrations are also rejected during Initialize.
        if (StrictRegisteredOnlyMode)
        {
            ThrowStrictMissingMetadataException(messageType);
        }

        LogGenericMessageTypeWarning(messageType);

        var parentMessages = GetRuntimeMessageHierarchy(messageType);

        metadata = new MessageMetadata(messageType, [messageType, .. parentMessages]);

        messages[messageType.TypeHandle] = metadata;
        cachedTypes.TryAdd(messageType.AssemblyQualifiedName, messageType);

        return metadata;
    }

    [DoesNotReturn]
    static void ThrowStrictMissingMetadataException(Type messageType) =>
        throw new Exception($"Could not find metadata for '{messageType.FullName}' because the endpoint runs in strict registered-only message metadata mode.{Environment.NewLine}Ensure one of the following registration paths is used:{Environment.NewLine}1. Register the message type before the endpoint starts using 'AddMessageType<TMessage>()' or 'RegisterMessageTypeWithHierarchy'.{Environment.NewLine}2. If '{messageType.FullName}' is handled by a handler or saga, register the handler or saga with 'AddHandler<T>()' or 'AddSaga<T>()' and the message type with 'AddMessageType<TMessage>()'.{Environment.NewLine}In either case, ensure '{messageType.FullName}' implements either 'IMessage', 'IEvent' or 'ICommand' or alternatively, if you don't want to implement an interface, you can use 'Unobtrusive Mode'.");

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

    /// <summary>
    /// When enabled, message metadata is only resolved for types registered up front (e.g. via the source-generated
    /// <c>AddMessageType&lt;T&gt;</c> registration) and no runtime registration, hierarchy inference, or dynamic type
    /// loading is performed. Must be set before <see cref="Initialize"/> so pre-initialization registrations are
    /// enforced against the strict policy.
    /// </summary>
    internal bool StrictRegisteredOnlyMode { get; set; }
    readonly List<PreRegisteredHierarchy> preRegisteredMessagesWithHierarchy = [];
    readonly ConcurrentDictionary<string, RoutingType> routingTypes = new();
    readonly List<Type> preRegisteredMessageTypes = [];
    readonly ConcurrentDictionary<RuntimeTypeHandle, MessageMetadata> messages = new();
    readonly ConcurrentDictionary<string, Type> cachedTypes = new();
    Func<Type, bool> isMessageType;
    bool allowDynamicTypeLoading;

    static readonly ILog Logger = LogManager.GetLogger<MessageMetadataRegistry>();

    // These wrappers keep the type's annotation when it is stored in collections, where the linker would lose it.
    readonly record struct PreRegisteredHierarchy
    {
        [DynamicallyAccessedMembers(DynamicMemberTypeAccess.MessageRouting)]
        public Type MessageType { get; init; }

        public IEnumerable<Type> Hierarchy { get; init; }
    }

    readonly record struct RoutingType
    {
        [DynamicallyAccessedMembers(DynamicMemberTypeAccess.MessageRouting)]
        public Type Type { get; init; }
    }
}