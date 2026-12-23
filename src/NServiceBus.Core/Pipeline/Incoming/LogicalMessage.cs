#nullable enable

namespace NServiceBus.Pipeline;

using System;
using System.Diagnostics.CodeAnalysis;
using Unicast.Messages;

/// <summary>
/// The logical message.
/// </summary>
public class LogicalMessage
{
    /// <summary>
    /// Create a new <see cref="LogicalMessage"/> instance containing a message object and it's corresponding <see cref="MessageMetadata"/>.
    /// </summary>
    public LogicalMessage(MessageMetadata metadata, object message)
    {
        Instance = message;
        Metadata = metadata;
    }

    /// <summary>
    /// The <see cref="Type" /> of the message instance.
    /// </summary>
    [DynamicallyAccessedMembers(DynamicMemberTypeAccess.Message)]
    public Type MessageType => Metadata.MessageType;


    /// <summary>
    /// Message metadata.
    /// </summary>
    public MessageMetadata Metadata { get; internal set; }

    /// <summary>
    /// The message instance.
    /// </summary>
    public object Instance { get; internal set; }
}