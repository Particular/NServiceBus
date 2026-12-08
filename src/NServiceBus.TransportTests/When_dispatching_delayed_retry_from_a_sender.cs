namespace NServiceBus.TransportTests;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DelayedDelivery;
using NUnit.Framework;
using Routing;
using Transport;

public class When_dispatching_delayed_retry_from_a_sender : NServiceBusTransportTest
{
    [Test]
    public async Task Should_receive_the_retry()
    {
        var retryReceived = CreateTaskCompletionSource();

        var sender = await CreateSender([]);

        await StartPump(
            (context, _) =>
            {
                if (!context.Headers.ContainsKey(Headers.DelayedRetries))
                {
                    throw new Exception("Simulated exception");
                }

                retryReceived.SetResult();
                return Task.CompletedTask;
            },
            async (context, cancellationToken) =>
            {
                var headers = new Dictionary<string, string>(context.Headers) { [Headers.DelayedRetries] = "1" };
                var retry = new TransportOperation(
                    new OutgoingMessage(context.NativeMessageId, headers, context.Body),
                    new UnicastAddressTag(receiver.ReceiveAddress),
                    new DispatchProperties { DelayDeliveryWith = new DelayDeliveryWith(TimeSpan.FromSeconds(1)) });

                await sender.Dispatch(new TransportOperations(retry), context.TransportTransaction, cancellationToken);

                return ErrorHandleResult.Handled;
            },
            TransportTransactionMode.ReceiveOnly);

        await SendMessage(InputQueueName);

        await retryReceived.Task;
    }
}