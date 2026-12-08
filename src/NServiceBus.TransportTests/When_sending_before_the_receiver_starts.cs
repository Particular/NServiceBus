namespace NServiceBus.TransportTests;

using System.Threading.Tasks;
using NUnit.Framework;
using Transport;

public class When_sending_before_the_receiver_starts : NServiceBusTransportTest
{
    [Test]
    public async Task Should_keep_messages_sent_to_a_sending_address()
    {
        var messageReceived = CreateTaskCompletionSource();
        var queue = GetInputQueueName(TransportTransactionMode.ReceiveOnly);

        // Initialize must run after the test method has yielded, where the stack no longer identifies the test class
        await Task.Yield();

        await Initialize(
            (_, _) =>
            {
                messageReceived.SetResult();
                return Task.CompletedTask;
            },
            (_, _) => Task.FromResult(ErrorHandleResult.Handled),
            TransportTransactionMode.ReceiveOnly);

        Assert.That(InputQueueName, Is.EqualTo(queue));

        var sender = await CreateSender([queue]);
        await SendMessage(sender, queue);

        await receiver.StartReceive();

        await messageReceived.Task;
    }
}