#nullable enable

namespace NServiceBus;

using System.Threading;
using System.Threading.Tasks;
using Transport;

/// <summary>
/// Records on the message which extra receiver of the main pipeline received it.
/// </summary>
sealed class MarkingPipelineExecutor(IPipelineExecutor inner, string receiverName) : IPipelineExecutor
{
    public Task Invoke(MessageContext messageContext, CancellationToken cancellationToken = default)
    {
        messageContext.Extensions.Set(new ReceivedByMainPipelineReceiver(receiverName));
        return inner.Invoke(messageContext, cancellationToken);
    }
}

sealed record ReceivedByMainPipelineReceiver(string Name);
