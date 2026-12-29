#nullable enable

namespace NServiceBus.MessageInterfaces.MessageMapper.Reflection;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

/// <summary>
/// A trimming/AOT-safe <see cref="IMessageMapper" /> that does not rely on dynamic code generation.
/// </summary>
/// <remarks>
/// NServiceBus uses this mapper when its reflection-based features are disabled, which is the default for trimmed and
/// Native AOT applications, or when the runtime does not support dynamic code. Interface-based messages require a
/// generated concrete proxy, and this mapper does not generate proxies. This mapper maps types as identity
/// (concrete types stay as-is), does not map type names to types, and instantiates concrete types directly
/// through their public parameterless constructor when they have one. Any attempt to create or
/// resolve a proxy for an interface or an abstract class throws <see cref="NotSupportedException" /> at the point of use,
/// rather than at startup.
/// </remarks>
public sealed class TrimmingSafeMessageMapper : IMessageMapper
{
    /// <summary>
    /// Does nothing. This mapper does not generate proxies.
    /// </summary>
    public void Initialize(IEnumerable<Type>? types)
    {
        // Intentionally a no-op. This mapper does not generate proxies for interfaces,
        // and concrete types do not require initialization.
    }

    /// <summary>
    /// Returns the given concrete type unchanged. Interface or abstract types cannot be mapped to a generated
    /// concrete implementation because this mapper does not generate proxies. Failing here (rather than returning the
    /// interface and letting the serializer fail opaquely later) keeps the deserialization error actionable.
    /// </summary>
    /// <exception cref="NotSupportedException">Thrown when <paramref name="t" /> is an interface or abstract type. Interface-based messages require a generated proxy, which this mapper does not provide; publish a concrete type that implements the interface instead.</exception>
    public Type? GetMappedTypeFor(Type t)
    {
        ArgumentNullException.ThrowIfNull(t);

        if (t.IsInterface || t.IsAbstract)
        {
            throw new NotSupportedException(
                $"Mapping interface or abstract type '{t.FullName}' to a concrete implementation is not supported by the trimming-safe message mapper, because it does not generate proxies. NServiceBus uses this mapper when its reflection-based features are disabled, for example under trimming or Native AOT. " +
                "Publish a concrete type that implements the interface instead of the interface itself so it can be deserialized directly.");
        }

        return t;
    }

    /// <summary>
    /// Returns <c>null</c>. This mapper does not map type names to types.
    /// </summary>
    public Type? GetMappedTypeFor(string typeName) => null;

    /// <summary>
    /// Instantiates a concrete message type with its public parameterless constructor, or without running a constructor when the type has none.
    /// </summary>
    /// <exception cref="NotSupportedException">Thrown when <typeparamref name="T" /> is an interface or abstract type. Interface-based messages require a generated proxy, which this mapper does not provide; use a concrete type instead.</exception>
    public T CreateInstance<[DynamicallyAccessedMembers(IMessageCreator.CreatorMembersRequired)] T>() => (T)CreateInstance(typeof(T));

    /// <summary>
    /// Instantiates a concrete message type with its public parameterless constructor, or without running a constructor when the type has none, then applies the given action.
    /// </summary>
    /// <exception cref="NotSupportedException">Thrown when <typeparamref name="T" /> is an interface or abstract type. Interface-based messages require a generated proxy, which this mapper does not provide; use a concrete type instead.</exception>
    public T CreateInstance<[DynamicallyAccessedMembers(IMessageCreator.CreatorMembersRequired)] T>(Action<T> action)
    {
        var result = CreateInstance<T>();
        action(result);
        return result;
    }

    /// <summary>
    /// Instantiates a concrete message type with its public parameterless constructor, or without running a constructor when the type has none.
    /// </summary>
    /// <exception cref="NotSupportedException">Thrown when <paramref name="t" /> is an interface or abstract type. Interface-based messages require a generated proxy, which this mapper does not provide; use a concrete type instead.</exception>
    public object CreateInstance([DynamicallyAccessedMembers(IMessageCreator.CreatorMembersRequired)] Type t)
    {
        ArgumentNullException.ThrowIfNull(t);

        if (t.IsInterface || t.IsAbstract)
        {
            throw new NotSupportedException(
                $"Creating an instance of interface or abstract type '{t.FullName}' is not supported by the trimming-safe message mapper, because it does not generate proxies. NServiceBus uses this mapper when its reflection-based features are disabled, for example under trimming or Native AOT. " +
                "Use concrete message types instead of interface-based messages in these scenarios.");
        }

        return t.GetConstructor(Type.EmptyTypes)?.Invoke(null) ?? RuntimeHelpers.GetUninitializedObject(t);
    }
}