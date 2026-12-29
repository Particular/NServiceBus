#nullable enable

namespace NServiceBus.Sagas;

using System;
using System.Diagnostics.CodeAnalysis;

/// <summary>
/// Generated code marks the sagas of an assembly that call saga timeout management APIs, so the endpoint can fail at startup when they cannot work.
/// </summary>
[Experimental("NSBEXP0001")]
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class SagaUsesTimeoutManagementAttribute(Type sagaType) : Attribute
{
    /// <summary>
    /// The saga type that calls timeout management APIs.
    /// </summary>
    public Type SagaType { get; } = sagaType;
}
