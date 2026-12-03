#nullable enable

namespace NServiceBus;

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Extensibility;
using Pipeline;

abstract class OutgoingContext : BehaviorContext, IOutgoingContext, IOperationPropertiesOwner
{
    protected OutgoingContext(string messageId, Dictionary<string, string> headers, IBehaviorContext parentContext)
        : base(parentContext)
    {
        Headers = headers;
        MessageId = messageId;
        OperationProperties = (parentContext as IOperationPropertiesOwner)?.OperationProperties;
    }

    public ContextBag? OperationProperties { get; protected set; }

    public string MessageId { get; }

    public Dictionary<string, string> Headers { get; }

    [RequiresUnreferencedCode(MessageOperations.RuntimeTypeRoutingTrimmingMessage)]
    public Task Send(object message, SendOptions options)
    {
        return MessageOperations.Send(this, message, options);
    }

    [OverloadResolutionPriority(-1)]
    public Task Send<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] T>(T message, SendOptions options)
    {
        return MessageOperations.Send(this, message, options);
    }

    public Task Send(object message, [DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] Type messageType, SendOptions options)
    {
        return MessageOperations.Send(this, message, messageType, options);
    }

    public Task Send<[DynamicallyAccessedMembers(IMessageCreator.CreatorMembersRequired)] T>(Action<T> messageConstructor, SendOptions options)
    {
        return MessageOperations.Send(this, messageConstructor, options);
    }

    [RequiresUnreferencedCode(MessageOperations.RuntimeTypeRoutingTrimmingMessage)]
    public Task Publish(object message, PublishOptions options)
    {
        return MessageOperations.Publish(this, message, options);
    }

    [OverloadResolutionPriority(-1)]
    public Task Publish<[DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] T>(T message, PublishOptions options)
    {
        return MessageOperations.Publish(this, message, options);
    }

    public Task Publish(object message, [DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)] Type messageType, PublishOptions options)
    {
        return MessageOperations.Publish(this, message, messageType, options);
    }

    public Task Publish<[DynamicallyAccessedMembers(IMessageCreator.CreatorMembersRequired)] T>(Action<T> messageConstructor, PublishOptions publishOptions)
    {
        return MessageOperations.Publish(this, messageConstructor, publishOptions);
    }

    public Task Subscribe(Type eventType, SubscribeOptions options)
    {
        return MessageOperations.Subscribe(this, eventType, options);
    }

    public Task Unsubscribe(Type eventType, UnsubscribeOptions options)
    {
        return MessageOperations.Unsubscribe(this, eventType, options);
    }
}