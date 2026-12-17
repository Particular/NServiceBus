#nullable enable

namespace NServiceBus;

using System.Text.Json.Serialization.Metadata;
using NServiceBus.Routing;
using NServiceBus.ServicePlatform;
using NServiceBus.Transport;

class MessagingBasedServicePlatformChannel(IMessageDispatcher messageDispacther, UnicastAddressTag unicastAddressTag, string? receiveAddress) : ServicePlatformChannel
{
    public override ServicePlatformSender<TMessage> CreateSender<TMessage>(JsonTypeInfo<TMessage> jsonTypeInfo)
        => new MessagingBasedServicePlatformSender<TMessage>(jsonTypeInfo, messageDispacther, unicastAddressTag, receiveAddress);

    internal override ServicePlatformChannel ForQueue(string queue) => new MessagingBasedServicePlatformChannel(messageDispacther, new UnicastAddressTag(queue), receiveAddress);
}
