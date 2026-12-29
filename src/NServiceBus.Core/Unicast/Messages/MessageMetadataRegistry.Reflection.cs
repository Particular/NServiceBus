#nullable enable

namespace NServiceBus.Unicast.Messages;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;

public partial class MessageMetadataRegistry
{
    /// <summary>
    /// Registers the potential message types and infers their hierarchy at runtime.
    /// </summary>
    /// <remarks>
    /// When the <c>NServiceBus.IsReflectionEnabled</c> feature switch is disabled, the hierarchy cannot be inferred. A message type
    /// that is not also registered with <see cref="RegisterMessageTypeWithHierarchy"/> then causes an exception when the registry is
    /// initialized, or when it is registered after initialization.
    /// </remarks>
    /// <param name="messageTypes">The potential message types are checked against the convention when the registry is initialized.</param>
    /// <exception cref="Exception">Thrown after initialization when the <c>NServiceBus.IsReflectionEnabled</c> feature switch is disabled
    /// and a message type is not registered with its hierarchy.</exception>
    [RequiresUnreferencedCode("Registering a message type without its hierarchy infers the hierarchy at runtime and does not preserve the members of the message type. Use RegisterMessageTypeWithHierarchy instead.")]
    public void RegisterMessageTypes(IEnumerable<Type> messageTypes)
    {
        foreach (var messageType in messageTypes)
        {
            RegisterMessageType(messageType);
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

    [RequiresUnreferencedCode("Loading a message type by name can find a type whose members were trimmed.")]
    Type? GetType(string messageTypeIdentifier)
    {
        if (allowDynamicTypeLoading)
        {
            try
            {
                var type = Type.GetType(messageTypeIdentifier);
                if (type is null)
                {
                    type = Type.GetType(messageTypeIdentifier, LoadAssemblyIgnoringVersion, null);
                    if (type is not null && Logger.IsDebugEnabled)
                    {
                        Logger.DebugFormat("Message type: '{0}' was loaded as '{1}' ignoring assembly versions", messageTypeIdentifier, type.AssemblyQualifiedName);
                    }
                }

                return type;
            }
            catch (Exception ex)
            {
                Logger.Warn($"Message type identifier '{messageTypeIdentifier}' could not be loaded", ex);
            }
        }
        else
        {
            Logger.Warn($"Unknown message type identifier '{messageTypeIdentifier}'. Dynamic type loading is disabled. Make sure the type is loaded before starting the endpoint or enable dynamic type loading.");
        }

        return null;
    }

    static Assembly? LoadAssemblyIgnoringVersion(AssemblyName assemblyName)
    {
        assemblyName.Version = null;
        try
        {
            return Assembly.Load(assemblyName);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    [RequiresUnreferencedCode("Loading an event type by name requires its interfaces to be preserved.")]
    [return: DynamicallyAccessedMembers(DynamicMemberTypeAccess.MessageRouting)]
    static Type LoadRoutingType(string messageTypeIdentifier) => Type.GetType(messageTypeIdentifier, true)!;

    [RequiresUnreferencedCode("Registering a message type without its hierarchy does not preserve the members of the message type.")]
    MessageMetadata CreateMetadataWithRuntimeHierarchy(Type messageType) =>
        new(messageType, [messageType, .. GetRuntimeMessageHierarchy(messageType)]);

    [RequiresUnreferencedCode("Inferring the message hierarchy at runtime requires the interfaces and base types of the message type to be preserved.")]
    Type[] GetRuntimeMessageHierarchy(Type messageType)
    {
        var parentTypes = new List<Type>(messageType.GetInterfaces());

        var currentBaseType = messageType.BaseType;
        var objectType = typeof(object);
        while (currentBaseType != null && currentBaseType != objectType)
        {
            parentTypes.Add(currentBaseType);
            currentBaseType = currentBaseType.BaseType;
        }

        return [.. parentTypes
            .Where(isMessageType)
            .OrderByDescending(static type =>
            {
                if (type.IsInterface)
                {
                    return type.GetInterfaces().Length;
                }

                var result = 0;
                while (type.BaseType != null)
                {
                    result++;
                    type = type.BaseType;
                }

                return result;
            })];
    }
}
