using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;

namespace VirtualMouse.Core;

public sealed class MouseConnection(Action<string> log) : IDisposable
{
    private TcpClient? client;
    private Action? closeStreamTransport;
    private readonly Channel<MouseMessage> outgoing = Channel.CreateBounded<MouseMessage>(
        new BoundedChannelOptions(128)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait
        });
    private StreamReader? reader;
    private StreamWriter? writer;
    private float remainderX;
    private float remainderY;

    public async Task ConnectAsync(
        IPAddress address, int port, string token, CancellationToken cancellationToken)
    {
        var tcp = new TcpClient { NoDelay = true };
        client = tcp;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        await tcp.ConnectAsync(address, port, timeout.Token);
        var stream = tcp.GetStream();
        await AuthenticateAsync(stream, stream, token, timeout.Token);
    }

    public async Task ConnectAsync(
        Stream input, Stream output, Action closeTransport, string? token, CancellationToken cancellationToken)
    {
        closeStreamTransport = closeTransport;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var cancellation = timeout.Token.Register(CloseTransport);
        await AuthenticateAsync(input, output, token, timeout.Token);
    }

    private async Task AuthenticateAsync(Stream input, Stream output, string? token, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        reader = Protocol.CreateReader(input);
        writer = Protocol.CreateWriter(output);
        await writer.WriteLineAsync(Protocol.Encode(
            new("auth", Token: token, Version: Protocol.Version)).AsMemory(), cancellationToken);
        var reply = await ReadReplyAsync(cancellationToken);
        if (reply.Type != "ready" || reply.Version != Protocol.Version)
            throw new MouseConnectionException(
                MouseErrorCode.ProtocolMismatch,
                "Incompatible server protocol version.");
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task[] loops =
        [
            WriteLoopAsync(lifetime.Token),
            ReadLoopAsync(lifetime.Token),
            HeartbeatAsync(lifetime.Token)
        ];
        var finished = await Task.WhenAny(loops);
        await lifetime.CancelAsync();
        CloseTransport();
        try
        {
            await finished;
        }
        finally
        {
            await Task.WhenAll(loops).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            foreach (var loop in loops)
                if (loop != finished && loop.Exception is { } error)
                    log($"Transport shutdown: {error.GetBaseException().Message}");
        }
    }

    public void Send(Gesture gesture)
    {
        if (gesture.Kind != GestureKind.Move)
        {
            Queue(new("click", Button: gesture.Kind switch
            {
                GestureKind.LeftClick => "left",
                GestureKind.DoubleClick => "double",
                _ => throw new ArgumentOutOfRangeException(nameof(gesture))
            }));
            return;
        }
        float x = gesture.Dx + remainderX;
        float y = gesture.Dy + remainderY;
        int dx = (int)x;
        int dy = (int)y;
        remainderX = x - dx;
        remainderY = y - dy;
        while (dx != 0 || dy != 0)
        {
            int partX = Math.Clamp(dx, -Protocol.MaxDelta, Protocol.MaxDelta);
            int partY = Math.Clamp(dy, -Protocol.MaxDelta, Protocol.MaxDelta);
            Queue(new("move", Dx: partX, Dy: partY));
            dx -= partX;
            dy -= partY;
        }
    }

    private void Queue(MouseMessage message)
    {
        if (!outgoing.Writer.TryWrite(message))
            throw new MouseConnectionException(
                MouseErrorCode.SendQueueFull,
                "Connection send queue is full. Check Wi-Fi or Bluetooth and reconnect.");
    }

    public void SetLeftButton(bool pressed) =>
        Queue(new(pressed ? Protocol.LeftDown : Protocol.LeftUp));

    public void ClickRight() => Queue(new("click", Button: "right"));

    private async Task WriteLoopAsync(CancellationToken cancellationToken)
    {
        await foreach (var message in outgoing.Reader.ReadAllAsync(cancellationToken))
            await writer!.WriteLineAsync(Protocol.Encode(message).AsMemory(), cancellationToken);
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Protocol.IdleTimeout);
            using var cancellation = closeStreamTransport is null
                ? default : timeout.Token.Register(CloseTransport);
            var reply = await ReadReplyAsync(timeout.Token);
            if (reply.Type != "pong")
                throw new MouseConnectionException(
                    MouseErrorCode.UnexpectedMessage,
                    "Server returned an unexpected message.");
        }
    }

    private async Task HeartbeatAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(cancellationToken))
            Queue(new("ping"));
    }

    private async Task<MouseMessage> ReadReplyAsync(CancellationToken cancellationToken)
    {
        var line = await Protocol.ReadLineAsync(reader!, cancellationToken)
            ?? throw new MouseConnectionException(
                MouseErrorCode.ConnectionClosed,
                "Server closed the connection.");
        var reply = Protocol.Decode(line);
        if (reply.Type == "error")
        {
            var (code, message) = reply.Error switch
            {
                "authentication_failed" => (MouseErrorCode.AuthenticationFailed, "Invalid pairing code or incompatible protocol version."),
                "controller_busy" => (MouseErrorCode.ControllerBusy, "Another device is already controlling the computer."),
                "pairing_throttled" => (MouseErrorCode.PairingThrottled, "Too many failed pairing attempts. Please wait 30 seconds."),
                "rate_limit" => (MouseErrorCode.RateLimit, "Touch events sent too frequently; connection closed."),
                "invalid_input" => (MouseErrorCode.InvalidInput, "Server rejected an invalid mouse command."),
                _ => (MouseErrorCode.ServerError, $"Server error: {reply.Error}")
            };
            throw new MouseConnectionException(code, message, reply.Error);
        }
        return reply;
    }

    public void Dispose()
    {
        outgoing.Writer.TryComplete();
        CloseTransport();
    }

    private void CloseTransport()
    {
        Interlocked.Exchange(ref closeStreamTransport, null)?.Invoke();
        Interlocked.Exchange(ref client, null)?.Dispose();
    }
}
