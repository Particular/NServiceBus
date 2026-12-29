#nullable enable

namespace NServiceBus.Sagas;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

/// <summary>
/// Contains metadata for known sagas.
/// </summary>
public partial class SagaMetadata
{
    /// <summary>
    /// Returns the list of messages that is associated with this saga.
    /// </summary>
    public IReadOnlyCollection<SagaMessage> AssociatedMessages { get; private set; }

    /// <summary>
    /// Gets the list of finders for this saga.
    /// </summary>
    public IReadOnlyCollection<SagaFinderDefinition> Finders => [.. sagaFinders.Values];

    /// <summary>
    /// The name of the saga.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The name of the saga data entity.
    /// </summary>
    public string EntityName { get; }

    /// <summary>
    /// The type of the related saga entity.
    /// </summary>
    [DynamicallyAccessedMembers(DynamicMemberTypeAccess.SagaData)]
    public Type SagaEntityType { get; }

    /// <summary>
    /// The type for this saga.
    /// </summary>
    [DynamicallyAccessedMembers(DynamicMemberTypeAccess.Saga)]
    public Type SagaType { get; }

    /// <summary>
    /// Set by generated registration code when the saga calls timeout management APIs that need a persistence with timeout management support.
    /// </summary>
    internal bool UsesTimeoutManagementApis { get; set; }

    internal ISagaNotFoundHandlerInvocation NotFoundHandler { get; }

    internal ISagaLoader Loader { get; }

    internal Func<IContainSagaData> SagaDataFactory { get; }

    /// <summary>
    /// Property this saga is correlated on.
    /// </summary>
    public bool TryGetCorrelationProperty([NotNullWhen(true)] out CorrelationPropertyMetadata? property)
    {
        property = correlationProperty;

        return property != null;
    }

    /// <summary>
    /// True if the specified message type is allowed to start the saga.
    /// </summary>
    public bool IsMessageAllowedToStartTheSaga(string messageType)
    {
        ArgumentNullException.ThrowIfNull(messageType);
        return messageNamesAllowedToStartTheSaga.Contains(messageType);
    }

    /// <summary>
    /// Gets the configured finder for this message.
    /// </summary>
    /// <param name="messageType">The message <see cref="MemberInfo.Name" />.</param>
    /// <param name="finderDefinition">The finder if present.</param>
    /// <returns>True if a finder exists.</returns>
    public bool TryGetFinder(string messageType, [NotNullWhen(true)] out SagaFinderDefinition? finderDefinition)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageType);
        return sagaFinders.TryGetValue(messageType, out finderDefinition);
    }

    /// <summary>
    /// Bulk creates <see cref="SagaMetadata" /> instances from a collection of potential Saga types.
    /// </summary>
    /// <param name="sagaTypes">Potential saga types.</param>
    /// <returns>Saga metadata for all the found saga types.</returns>
    [RequiresDynamicCode(DynamicCodeMessage)]
    [RequiresUnreferencedCode(TrimmingMessage)]
    public static IEnumerable<SagaMetadata> CreateMany(IEnumerable<Type> sagaTypes)
    {
        ArgumentNullException.ThrowIfNull(sagaTypes);

        var sagaMetadata = new List<SagaMetadata>();

        foreach (var sagaType in sagaTypes.Where(IsSagaType))
        {
            sagaMetadata.Add(CreateSagaOfTSagaMethod.InvokeGeneric<SagaMetadata>(sagaType)!);
        }

        return sagaMetadata;

        static bool IsSagaType(Type t) => typeof(Saga).IsAssignableFrom(t) && t != typeof(Saga) && t is { IsGenericType: false, IsAbstract: false };
    }

    /// <summary>
    /// Creates a <see cref="SagaMetadata" /> from a specific Saga type.
    /// </summary>
    /// <typeparam name="TSaga">A type representing a Saga. Must be a non-generic type inheriting from <see cref="Saga" />.</typeparam>
    /// <returns>An instance of <see cref="SagaMetadata" /> describing the Saga.</returns>
    [RequiresDynamicCode(DynamicCodeMessage)]
    [RequiresUnreferencedCode(TrimmingMessage)]
    public static SagaMetadata Create<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Saga)] TSaga>() where TSaga : Saga
    {
        var sagaType = typeof(TSaga);
        var genericArguments = GetBaseSagaType(sagaType).GetGenericArguments();
        if (genericArguments.Length != 1)
        {
            throw new Exception($"'{sagaType.Name}' saga type does not implement Saga<T>");
        }

        var associatedMessages = GetAssociatedMessages(sagaType);

        var sagaEntityType = genericArguments.Single();

        return CreateSagaOfTSagaTEntityMethod.InvokeGeneric<SagaMetadata>([associatedMessages, null, null], [sagaType, sagaEntityType])!;
    }

    /// <summary>
    /// Creates a <see cref="SagaMetadata" /> from a specific Saga type.
    /// </summary>
    /// <param name="associatedMessages">The list of associated saga messages.</param>
    /// <param name="correlationPropertyAccessor">An optional accessor for the correlation property.</param>
    /// <param name="propertyAccessors">An optional list of property accessors.</param>
    /// <typeparam name="TSaga">A type representing a Saga. Must be a non-generic type inheriting from <see cref="Saga" />.</typeparam>
    /// <typeparam name="TSagaData">A type representing the SagaDataType. Must be a non-generic type implementing <see cref="IContainSagaData"/>.</typeparam>
    /// <returns>An instance of <see cref="SagaMetadata" /> describing the Saga.</returns>
    public static SagaMetadata Create<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Saga)] TSaga, [DynamicallyAccessedMembers(DynamicMemberTypeAccess.SagaData)] TSagaData>(IReadOnlyCollection<SagaMessage> associatedMessages, CorrelationPropertyAccessor? correlationPropertyAccessor = null, IReadOnlyCollection<MessagePropertyAccessor>? propertyAccessors = null)
        where TSaga : Saga<TSagaData>
        where TSagaData : class, IContainSagaData, new()
    {
        var sagaType = typeof(TSaga);
        var sagaEntityType = typeof(TSagaData);

        var saga = (Saga)RuntimeHelpers.GetUninitializedObject(sagaType);

        var mapper = new SagaMapper(sagaType, associatedMessages, propertyAccessors ?? [], correlationPropertyAccessor);

        saga.ConfigureHowToFindSaga(mapper);

        return new SagaMetadata(sagaType, sagaEntityType, associatedMessages, mapper.FinalizeMapping(), static () => new TSagaData(), new LoadSagaByIdWrapper<TSagaData>());
    }

    SagaMetadata([DynamicallyAccessedMembers(DynamicMemberTypeAccess.Saga)] Type sagaType, [DynamicallyAccessedMembers(DynamicMemberTypeAccess.SagaData)] Type sagaEntityType, IReadOnlyCollection<SagaMessage> messages, SagaMapping mapping, Func<IContainSagaData> sagaDataFactory, ISagaLoader sagaLoader)
    {
        correlationProperty = mapping.CorrelationProperty;
        Name = sagaType.FullName!;
        EntityName = sagaEntityType.FullName!;
        SagaEntityType = sagaEntityType;
        SagaType = sagaType;
        NotFoundHandler = mapping.NotFoundHandler;
        SagaDataFactory = sagaDataFactory;
        Loader = sagaLoader;
        AssociatedMessages = messages;

        foreach (var sagaMessage in messages.Where(m => m.IsAllowedToStartSaga))
        {
            _ = messageNamesAllowedToStartTheSaga.Add(sagaMessage.MessageTypeName);
        }

        sagaFinders = [];

        foreach (var finder in mapping.Finders)
        {
            sagaFinders[finder.MessageType.FullName!] = finder;
        }
    }

    static List<SagaMessage> GetAssociatedMessages([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] Type sagaType)
    {
        var result = GetMessagesCorrespondingToFilterOnSaga(sagaType, typeof(IAmStartedByMessages<>))
            .Select(t => new SagaMessage(t, isAllowedToStart: true, isTimeout: false))
            .ToList();

        foreach (var messageType in GetMessagesCorrespondingToFilterOnSaga(sagaType, typeof(IHandleMessages<>)))
        {
            if (result.Any(m => m.MessageType == messageType))
            {
                continue;
            }

            result.Add(new SagaMessage(messageType, isAllowedToStart: false, isTimeout: false));
        }

        foreach (var messageType in GetMessagesCorrespondingToFilterOnSaga(sagaType, typeof(IHandleTimeouts<>)))
        {
            result.Add(new SagaMessage(messageType, isAllowedToStart: false, isTimeout: true));
        }

        return result;
    }

    static IEnumerable<Type> GetMessagesCorrespondingToFilterOnSaga([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)] Type sagaType, Type filter)
    {
        foreach (var interfaceType in sagaType.GetInterfaces())
        {
            if (!interfaceType.IsGenericType)
            {
                continue;
            }

            var genericDefinition = interfaceType.GetGenericTypeDefinition();
            if (genericDefinition != filter)
            {
                continue;
            }

            var args = interfaceType.GetGenericArguments();
            if (args is not { Length: 1 })
            {
                continue;
            }

            yield return args[0];
        }
    }

    static Type GetBaseSagaType(Type t)
    {
        var currentType = t.BaseType;
        var previousType = t;

        while (currentType != null)
        {
            if (currentType == typeof(Saga))
            {
                return previousType;
            }

            previousType = currentType;
            currentType = currentType.BaseType;
        }

        throw new InvalidOperationException();
    }

    readonly HashSet<string> messageNamesAllowedToStartTheSaga = [];
    readonly CorrelationPropertyMetadata? correlationProperty;
    readonly Dictionary<string, SagaFinderDefinition> sagaFinders;

    static readonly MethodInfo CreateSagaOfTSagaMethod = GetCreateSagaOfTSagaMethod();
    static readonly MethodInfo CreateSagaOfTSagaTEntityMethod = GetCreateSagaOfTSagaTEntityMethod();

    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026",
        Justification = "The returned method is only invoked on code paths that are annotated with RequiresUnreferencedCode")]
    [UnconditionalSuppressMessage("AOT", "IL3050",
        Justification = "The returned method is only invoked on code paths that are annotated with RequiresDynamicCode")]
    static MethodInfo GetCreateSagaOfTSagaMethod() => typeof(SagaMetadata)
        .GetMethod(nameof(Create), 1, BindingFlags.Public | BindingFlags.Static, []) ?? throw new MissingMethodException(nameof(Create));

    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026",
        Justification = "The returned method is only invoked on code paths that are annotated with RequiresUnreferencedCode")]
    [UnconditionalSuppressMessage("AOT", "IL3050",
        Justification = "The returned method is only invoked on code paths that are annotated with RequiresDynamicCode")]
    static MethodInfo GetCreateSagaOfTSagaTEntityMethod() => typeof(SagaMetadata)
        .GetMethod(nameof(Create), 2, BindingFlags.Public | BindingFlags.Static, [typeof(IReadOnlyCollection<SagaMessage>), typeof(CorrelationPropertyAccessor), typeof(IReadOnlyCollection<MessagePropertyAccessor>)]) ?? throw new MissingMethodException(nameof(Create));

    internal const string TrimmingMessage = "Saga discovery using assembly scanning might require access to unreferenced code.";
    internal const string DynamicCodeMessage = "Saga discovery using assembly scanning might rely on dynamic code generation which is not available with Ahead of Time compilation.";

    /// <summary>
    /// Details about a saga data property used to correlate messages hitting the saga.
    /// </summary>
    /// <remarks>
    /// Creates a new instance of <see cref="CorrelationPropertyMetadata" />.
    /// </remarks>
    /// <param name="name">The name of the correlation property.</param>
    /// <param name="type">The type of the correlation property.</param>
    /// <param name="propertyAccessor">The correlation property accessor.</param>
    public class CorrelationPropertyMetadata(string name, Type type, CorrelationPropertyAccessor propertyAccessor)
    {
        /// <summary>
        /// The name of the correlation property.
        /// </summary>
        public string Name { get; } = name;

        /// <summary>
        /// The type of the correlation property.
        /// </summary>
        public Type Type { get; } = type;

        /// <summary>
        /// The correlation property accessor.
        /// </summary>
        public CorrelationPropertyAccessor Accessor { get; } = propertyAccessor;
    }
}