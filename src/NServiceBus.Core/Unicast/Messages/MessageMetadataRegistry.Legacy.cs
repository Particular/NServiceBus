#nullable enable

namespace NServiceBus.Unicast.Messages;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

public partial class MessageMetadataRegistry
{
    [RequiresUnreferencedCode("Loading a message type by name can find a type whose members were trimmed.")]
    Type? GetType(string messageTypeIdentifier)
    {
        if (allowDynamicTypeLoading)
        {
            try
            {
                return Type.GetType(messageTypeIdentifier);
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
