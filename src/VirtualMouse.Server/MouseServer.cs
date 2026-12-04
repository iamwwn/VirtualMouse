using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VirtualMouse.Core;

namespace VirtualMouse.Server;

public sealed class MouseServer(
    IPAddress address, int port, string token, IMouseInput input, Action<string> log)
{
    private readonly byte[] expectedToken = Encoding.ASCII.GetBytes(token);
    private readonly SemaphoreSlim connectionSlots = new(8);
    private int hasController;
    private long blockedUntil;
    private int failedPairings;

    public int BoundPort { get; private set; }

    public async Task RunAsync(Action started, CancellationToken cancellationToken, bool enableBluetooth = false)
    {
        var listener = new TcpListener(address, port);
        listener.Start(16);
        BoundPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task bluetooth = Task.CompletedTask;
        try
        {
            started();
            if (enableBluetooth)
                bluetooth = RunBluetoothAsync(lifetime.Token);
            await AcceptConnectionsAsync(listener.AcceptSocketAsync, isBluetooth: false, lifetime.Token);
        }
        finally
        {
            listener.Stop();
            await lifetime.CancelAsync();
            await bluetooth;
        }
    }

    private async Task RunBluetoothAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var listener = new RfcommListener(log);
            log("Bluetooth RFCOMM listening.");
            await AcceptConnectionsAsync(listener.AcceptAsync, isBluetooth: true, cancellationToken);
        }
        catch (Exception ex) when (ex is SocketException or PlatformNotSupportedException)
        {
            log($"Bluetooth RFCOMM unavailable; TCP remains active: {ex.Message}");
        }
    }

    private async Task AcceptConnectionsAsync(
        Func<CancellationToken, ValueTask<Socket>> accept, bool isBluetooth, CancellationToken cancellationToken)
    {
        using var sessionsLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var sessions = new List<Task>();
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var client = await accept(cancellationToken);
                if (!connectionSlots.Wait(0))
                {
                    log("Connection rejected: too many pending connections.");
                    client.Dispose();
                    continue;
                }
                sessions.RemoveAll(t => t.IsCompletedSuccessfully);
                sessions.Add(HandleClientAsync(client, isBluetooth, sessionsLifetime.Token));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            await sessionsLifetime.CancelAsync();
            await Task.WhenAll(sessions);
        }
    }

    private async Task HandleClientAsync(Socket client, bool isBluetooth, CancellationToken stop)
    {
        bool ownsControl = false;
        bool leftHeld = false;
        string peer = isBluetooth ? "Bluetooth" : "TCP";
        using (client)
        {
            try
            {
                peer = $"{peer} {client.RemoteEndPoint}";
                if (!isBluetooth)
                    client.NoDelay = true;
                using var stream = new NetworkStream(client);
                using var reader = Protocol.CreateReader(stream);
                await using var writer = Protocol.CreateWriter(stream);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                if (!isBluetooth && Environment.TickCount64 < Interlocked.Read(ref blockedUntil))
                {
                    await ReplyAsync(writer, new("error", Error: "pairing_throttled"), deadline.Token);
                    return;
                }

                string? line = await Protocol.ReadLineAsync(reader, deadline.Token);
                if (line is null)
                    return;
                var auth = Protocol.Decode(line);
                bool authenticated = auth.Type == "auth"
                    && auth.Version == Protocol.Version
                    && (isBluetooth || (auth.Token is not null && CryptographicOperations.FixedTimeEquals(
                        Encoding.UTF8.GetBytes(auth.Token), expectedToken)));
                if (!authenticated)
                {
                    if (!isBluetooth && Interlocked.Increment(ref failedPairings) >= 5)
                    {
                        Interlocked.Exchange(ref blockedUntil, Environment.TickCount64 + 30_000);
                        Interlocked.Exchange(ref failedPairings, 0);
                    }
                    log($"Pairing rejected: {peer}");
                    await ReplyAsync(writer, new("error", Error: "authentication_failed"), deadline.Token);
                    return;
                }
                ownsControl = Interlocked.CompareExchange(ref hasController, 1, 0) == 0;
                if (!ownsControl)
                {
                    await ReplyAsync(writer, new("error", Error: "controller_busy"), deadline.Token);
                    return;
                }

                await ReplyAsync(writer, new("ready", Version: Protocol.Version), deadline.Token);
                log($"Controller connected: {peer}");
                long windowStart = Environment.TickCount64;
                int messages = 0;
                while (!stop.IsCancellationRequested)
                {
                    deadline.CancelAfter(Protocol.IdleTimeout);
                    line = await Protocol.ReadLineAsync(reader, deadline.Token);
                    if (line is null)
                        break;
                    if (Environment.TickCount64 - windowStart >= 1000)
                    {
                        windowStart = Environment.TickCount64;
                        messages = 0;
                    }
                    if (++messages > 500)
                    {
                        await ReplyAsync(writer, new("error", Error: "rate_limit"), deadline.Token);
                        break;
                    }
                    var message = Protocol.Decode(line);
                    if (message.Type == "ping")
                        await ReplyAsync(writer, new("pong"), deadline.Token);
                    else if (message.Type == Protocol.LeftDown)
                    {
                        if (!leftHeld)
                        {
                            leftHeld = true;
                            input.Apply(message);
                        }
                    }
                    else if (message.Type == Protocol.LeftUp)
                    {
                        if (leftHeld)
                        {
                            input.Apply(message);
                            leftHeld = false;
                        }
                    }
                    else if (Protocol.IsInput(message)
                        && !(leftHeld && message.Type == "click" && message.Button is "left" or "double"))
                        input.Apply(message);
                    else
                    {
                        await ReplyAsync(writer, new("error", Error: "invalid_input"), deadline.Token);
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                if (!stop.IsCancellationRequested)
                    log($"Connection timed out: {peer}");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or SocketException
                or JsonException or DecoderFallbackException)
            {
                log($"Connection error ({peer}): {ex.Message}");
            }
            finally
            {
                if (ownsControl)
                {
                    if (leftHeld)
                    {
                        try
                        {
                            input.Apply(new(Protocol.LeftUp));
                        }
                        catch (IOException ex)
                        {
                            log($"Failed to release the left mouse button ({peer}): {ex.Message}");
                        }
                    }
                    Interlocked.Exchange(ref hasController, 0);
                    log($"Controller disconnected: {peer}");
                }
                connectionSlots.Release();
            }
        }
    }

    private static Task ReplyAsync(
        StreamWriter writer, MouseMessage reply, CancellationToken cancellationToken) =>
        writer.WriteLineAsync(Protocol.Encode(reply).AsMemory(), cancellationToken);
}
