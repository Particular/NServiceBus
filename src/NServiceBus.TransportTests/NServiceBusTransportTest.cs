namespace NServiceBus.TransportTests;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Logging;
using NUnit.Framework;
using Routing;
using Transport;

public abstract class NServiceBusTransportTest
{
    static NServiceBusTransportTest()
    {
        LogFactory = new TransportTestLoggerFactory();
#pragma warning disable CS0618 // UseFactory is deprecated; transport tests use it for test setup
        LogManager.UseFactory(LogFactory);
#pragma warning restore CS0618
    }

    [SetUp]
    public void SetUp()
    {
        testId = Guid.NewGuid().ToString();
        testName = FormatTestName(GetType());

        LogFactory.LogItems.Clear();

        //when using [TestCase] NUnit will reuse the same test instance so we need to make sure that the message pump is a fresh one
        transportInfrastructure = null;
        configurer = null;
        testCancellationTokenSource = Debugger.IsAttached ? new CancellationTokenSource() : new CancellationTokenSource(TestTimeout);
        receiver = null;
        senders = [];
        registrations = [];
        CustomizeTransportDefinition = _ => { };
    }

    [TearDown]
    public async Task TearDown()
    {
        await StopPump();
        await (transportInfrastructure != null ? transportInfrastructure.Shutdown() : Task.CompletedTask);
        foreach (var sender in senders)
        {
            await sender.Shutdown();
        }
        await (configurer != null ? configurer.Cleanup() : Task.CompletedTask);
        foreach (var registration in registrations)
        {
            registration.Dispose();
        }

        testCancellationTokenSource.Dispose();
    }

    protected async Task StartPump(OnMessage onMessage, OnError onError, TransportTransactionMode transactionMode,
        Action<string, Exception, CancellationToken> onCriticalError = null,
        PushRuntimeSettings pushRuntimeSettings = null,
        CancellationToken cancellationToken = default)
    {
        await Initialize(onMessage, onError, transactionMode, onCriticalError, pushRuntimeSettings,
            cancellationToken);

        await receiver.StartReceive(cancellationToken);
    }

    protected async Task Initialize(OnMessage onMessage, OnError onError, TransportTransactionMode transactionMode,
        Action<string, Exception, CancellationToken> onCriticalError = null,
        PushRuntimeSettings pushRuntimeSettings = null,
        CancellationToken cancellationToken = default)
    {
        onMessage = onMessage ?? throw new ArgumentNullException(nameof(onMessage));
        onError = onError ?? throw new ArgumentNullException(nameof(onError));

        configurer = TransportTestsConfiguration.Current.CreateTransportConfiguration();

        InputQueueName = configurer.GetInputQueueName(testName, transactionMode);
        ErrorQueueName = configurer.GetErrorQueueName(testName, transactionMode);

        var hostSettings = new HostSettings(
            InputQueueName,
            string.Empty,
            new StartupDiagnosticEntries(),
            (message, ex, token) =>
            {
                if (onCriticalError == null)
                {
                    testCancellationTokenSource.Cancel();
                    Assert.Fail($"{message}{Environment.NewLine}{ex}");
                }

                onCriticalError(message, ex, token);
            },
            true);

        var transportDefinition = configurer.CreateTransportDefinition();

        CustomizeTransportDefinition(transportDefinition);
        IgnoreUnsupportedTransactionModes(transportDefinition, transactionMode);

        if (OperatingSystem.IsWindows() && transactionMode == TransportTransactionMode.TransactionScope)
        {
            TransactionManager.ImplicitDistributedTransactions = true;
        }

        transportDefinition.TransportTransactionMode = transactionMode;

        transportInfrastructure = await configurer.Configure(transportDefinition, hostSettings, new QueueAddress(InputQueueName), ErrorQueueName, cancellationToken);

        receiver = transportInfrastructure.Receivers.Single().Value;

        await receiver.Initialize(
            pushRuntimeSettings ?? new PushRuntimeSettings(8),
            (context, token) =>
                context.Headers.Contains(TestIdHeaderName, testId) ? onMessage(context, token) : Task.CompletedTask,
            (context, token) =>
                context.Headers.Contains(TestIdHeaderName, testId) ? onError(context, token) : Task.FromResult(ErrorHandleResult.Handled),
            cancellationToken);

        RestartTestTimeout();
    }

    /// <summary>
    /// Initializes a send-only transport with installers enabled and the given sending addresses, the way core
    /// registers the error and audit queues, and returns its dispatcher. <see cref="TearDown"/> shuts the transport down.
    /// The transport definition comes from a separate <see cref="IConfigureTransportInfrastructure"/> instance,
    /// on which only <see cref="IConfigureTransportInfrastructure.CreateTransportDefinition"/> is called.
    /// </summary>
    protected async Task<IMessageDispatcher> CreateSender(string[] sendingAddresses, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sendingAddresses);

        var hostSettings = new HostSettings(
            $"{testName}Sender",
            string.Empty,
            new StartupDiagnosticEntries(),
            (message, ex, _) =>
            {
                testCancellationTokenSource.Cancel();
                Assert.Fail($"{message}{Environment.NewLine}{ex}");
            },
            true);

        var transportDefinition = TransportTestsConfiguration.Current.CreateTransportConfiguration().CreateTransportDefinition();
        CustomizeTransportDefinition(transportDefinition);

        var sender = await transportDefinition.Initialize(hostSettings, [], sendingAddresses, cancellationToken);
        senders.Add(sender);

        RestartTestTimeout();

        return sender.Dispatcher;
    }

    /// <summary>
    /// Gets the input queue name that <see cref="Initialize"/> uses for the given transaction mode, so a test can
    /// refer to the queue before the receiver exists.
    /// </summary>
    protected string GetInputQueueName(TransportTransactionMode transactionMode) =>
        TransportTestsConfiguration.Current.CreateTransportConfiguration().GetInputQueueName(testName, transactionMode);

    void RestartTestTimeout()
    {
        if (!Debugger.IsAttached)
        {
            testCancellationTokenSource.CancelAfter(TestTimeout);
        }
    }

    protected async Task StopPump(CancellationToken cancellationToken = default)
    {
        if (receiver == null)
        {
            return;
        }

        await receiver.StopReceive(cancellationToken);

        receiver = null;
    }

    static void IgnoreUnsupportedTransactionModes(TransportDefinition transportDefinition, TransportTransactionMode requestedTransactionMode)
    {
        if (!transportDefinition.GetSupportedTransactionModes().Contains(requestedTransactionMode))
        {
            Assert.Ignore($"Only relevant for transports supporting {requestedTransactionMode} or higher");
        }
    }

    protected Task SendMessage(
        string address,
        Dictionary<string, string> headers = null,
        TransportTransaction transportTransaction = null,
        DispatchProperties dispatchProperties = null,
        DispatchConsistency dispatchConsistency = DispatchConsistency.Default,
        byte[] body = null,
        CancellationToken cancellationToken = default) =>
        SendMessage(new UnicastAddressTag(address), headers, transportTransaction, dispatchProperties, dispatchConsistency, body, cancellationToken);

    protected Task SendMessage(
        AddressTag addressTag,
        Dictionary<string, string> headers = null,
        TransportTransaction transportTransaction = null,
        DispatchProperties dispatchProperties = null,
        DispatchConsistency dispatchConsistency = DispatchConsistency.Default,
        byte[] body = null,
        CancellationToken cancellationToken = default) =>
        SendMessage(transportInfrastructure.Dispatcher, addressTag, headers, transportTransaction, dispatchProperties, dispatchConsistency, body, cancellationToken);

    /// <summary>
    /// Sends a message through the given dispatcher, for example one returned by <see cref="CreateSender"/>.
    /// </summary>
    protected Task SendMessage(
        IMessageDispatcher dispatcher,
        string address,
        Dictionary<string, string> headers = null,
        CancellationToken cancellationToken = default) =>
        SendMessage(dispatcher, new UnicastAddressTag(address), headers, null, null, DispatchConsistency.Default, null, cancellationToken);

    Task SendMessage(
        IMessageDispatcher dispatcher,
        AddressTag addressTag,
        Dictionary<string, string> headers,
        TransportTransaction transportTransaction,
        DispatchProperties dispatchProperties,
        DispatchConsistency dispatchConsistency,
        byte[] body,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);

        var messageId = Guid.NewGuid().ToString();
        var message = new OutgoingMessage(messageId, headers ?? [], body ?? []);

        message.Headers.TryAdd(TestIdHeaderName, testId);

        transportTransaction ??= new TransportTransaction();

        var transportOperation = new TransportOperation(message, addressTag, dispatchProperties, dispatchConsistency);

        return dispatcher.Dispatch(new TransportOperations(transportOperation), transportTransaction, cancellationToken);
    }

    protected void OnTestTimeout(Action onTimeoutAction)
        => registrations.Add(testCancellationTokenSource.Token.Register(onTimeoutAction));

    protected TaskCompletionSource<TResult> CreateTaskCompletionSource<TResult>()
    {
        var source = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        if (!Debugger.IsAttached)
        {
            var tokenRegistration = testCancellationTokenSource.Token
                .Register(state => ((TaskCompletionSource<TResult>)state).TrySetException(new Exception("The test timed out.")), source);
            registrations.Add(tokenRegistration);
        }

        return source;
    }

    protected TaskCompletionSource CreateTaskCompletionSource()
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        if (!Debugger.IsAttached)
        {
            var tokenRegistration = testCancellationTokenSource.Token
                .Register(state => ((TaskCompletionSource)state).TrySetException(new Exception("The test timed out.")), source);
            registrations.Add(tokenRegistration);
        }

        return source;
    }

    protected static string GetTestName()
    {
        var index = 1;
        var frame = new StackFrame(index);
        Type type;

        while (true)
        {
            type = frame.GetMethod().DeclaringType;

            if (type != null && !type.IsAbstract && typeof(NServiceBusTransportTest).IsAssignableFrom(type))
            {
                break;
            }

            frame = new StackFrame(++index);
        }

        return FormatTestName(type);
    }

    static string FormatTestName(Type type)
    {
        var classCallingUs = type.FullName.Split('.').Last();

        var testName = classCallingUs.Split('+').First();

        testName = testName.Replace("When_", "");

        testName = Thread.CurrentThread.CurrentCulture.TextInfo.ToTitleCase(testName);

        testName = testName.Replace("_", "");

        return testName;
    }

    public CancellationToken TestTimeoutCancellationToken => testCancellationTokenSource.Token;

    protected string InputQueueName;
    protected string ErrorQueueName;
    protected static readonly TransportTestLoggerFactory LogFactory;
    /// <summary>
    /// The time a test has to complete. It starts when the test starts, and again each time <see cref="Initialize"/>,
    /// <see cref="StartPump"/>, or <see cref="CreateSender"/> finishes setting up infrastructure, so the time a
    /// transport needs to create queues and other resources does not count against the test.
    /// </summary>
    protected static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(30);
    protected Action<TransportDefinition> CustomizeTransportDefinition;
    protected IMessageReceiver receiver;

    string testId;
    string testName;

    CancellationTokenSource testCancellationTokenSource;
    IConfigureTransportInfrastructure configurer;
    List<CancellationTokenRegistration> registrations;
    TransportInfrastructure transportInfrastructure;
    List<TransportInfrastructure> senders;

    const string TestIdHeaderName = "TransportTest.TestId";
}