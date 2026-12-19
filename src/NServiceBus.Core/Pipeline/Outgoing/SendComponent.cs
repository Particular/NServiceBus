#nullable enable

namespace NServiceBus;

using System;
using MessageInterfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pipeline;
using Transport;

class SendComponent
{
    SendComponent(IMessageMapper messageMapper, IActivityFactory activityFactory)
    {
        this.messageMapper = messageMapper;
        this.activityFactory = activityFactory;
    }

    public static SendComponent Initialize(PipelineSettings pipelineSettings, HostingComponent.Configuration hostingConfiguration, RoutingComponent routingComponent, IMessageMapper messageMapper, EnvelopeComponent.Settings envelopeSettings)
    {
        pipelineSettings.Register(new AttachSenderRelatedInfoOnMessageBehavior(), "Makes sure that outgoing messages contains relevant info on the sending endpoint.");
        pipelineSettings.Register("AuditHostInformation", new AuditHostInformationBehavior(hostingConfiguration.HostInformation, hostingConfiguration.EndpointName), "Adds audit host information");
        pipelineSettings.Register("AddHostInfoHeaders", new AddHostInfoHeadersBehavior(hostingConfiguration.HostInformation, hostingConfiguration.EndpointName), "Adds host info headers to outgoing headers");

        pipelineSettings.Register("UnicastSendRouterConnector", sp => new SendConnector(routingComponent.UnicastSendRouterBuilder(sp)), "Determines how the message being sent should be routed");
        pipelineSettings.Register("UnicastReplyRouterConnector", new ReplyConnector(), "Determines how replies should be routed");


        pipelineSettings.Register(new OutgoingPhysicalToRoutingConnector(), "Starts the message dispatch pipeline");
        var envelopeWrappers = new EnvelopeWrapperRegistry(envelopeSettings);
        pipelineSettings.Register(b => new RoutingToDispatchConnector(hostingConfiguration.ActivityFactory, envelopeWrappers, b),
            "Decides if the current message should be batched or immediately be dispatched to the transport");
        pipelineSettings.Register(new BatchToDispatchConnector(), "Passes batched messages over to the immediate dispatch part of the pipeline");
        pipelineSettings.Register(b => new ImmediateDispatchTerminator(b.GetRequiredService<IMessageDispatcher>()), "Hands the outgoing messages over to the transport for immediate delivery");

        var sendComponent = new SendComponent(messageMapper, hostingConfiguration.ActivityFactory);

        return sendComponent;
    }

    public MessageOperations CreateMessageOperations(IServiceProvider builder, PipelineComponent pipelineComponent) =>
        new MessageOperations(
            messageMapper,
            pipelineComponent.CreatePipeline<IOutgoingPublishContext>(builder),
            pipelineComponent.CreatePipeline<IOutgoingSendContext>(builder),
            pipelineComponent.CreatePipeline<IOutgoingReplyContext>(builder),
            pipelineComponent.CreatePipeline<ISubscribeContext>(builder),
            pipelineComponent.CreatePipeline<IUnsubscribeContext>(builder),
            activityFactory,
            builder.GetRequiredService<ILogger<MessageOperations>>());

    readonly IActivityFactory activityFactory;
    readonly IMessageMapper messageMapper;
}