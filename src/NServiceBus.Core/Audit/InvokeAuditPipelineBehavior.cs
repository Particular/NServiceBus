#nullable enable

namespace NServiceBus;

using System;
using System.Threading.Tasks;
using Pipeline;
using Transport;

class InvokeAuditPipelineBehavior(
    string auditAddress,
    TimeSpan? timeToBeReceived,
    HeaderPool headerPool)
    : IForkConnector<IIncomingPhysicalMessageContext, IIncomingPhysicalMessageContext, IAuditContext>
{
    public async Task Invoke(IIncomingPhysicalMessageContext context, Func<IIncomingPhysicalMessageContext, Task> next)
    {
        await next(context).ConfigureAwait(false);

        context.Message.RevertToOriginalBodyIfNeeded();

        var auditHeaders = HeaderTracker.Rent(context.Extensions, headerPool, context.Message.Headers.Count);
        context.Message.Headers.CopyTo(auditHeaders);
        var processedMessage = new OutgoingMessage(context.Message.MessageId, auditHeaders, context.Message.Body);

        var auditContext = this.CreateAuditContext(processedMessage, auditAddress, timeToBeReceived, context);

        await this.Fork(auditContext).ConfigureAwait(false);
    }
}