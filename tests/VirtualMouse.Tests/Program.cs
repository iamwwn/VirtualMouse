using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using VirtualMouse.Core;
using VirtualMouse.Server;

var tests = new (string Name, Func<Task> Run)[]
{
    ("Linux uinput encodes signed motion and separate button transitions", () => Sync(() =>
    {
        static (int, int, int)[] Encode(MouseMessage message)
        {
            Span<LinuxMouseInput.InputEvent> events = stackalloc LinuxMouseInput.InputEvent[8];
            int count = LinuxMouseInput.Encode(message, events);
            return events[..count].ToArray().Select(e => ((int)e.Type, (int)e.Code, e.Value)).ToArray();
        }

        (int, int, int) sync = (0, 0, 0);
        (int, int, int) leftDown = (1, 0x110, 1), leftUp = (1, 0x110, 0);
        Check(Encode(new("move", Dx: -12, Dy: 8)).SequenceEqual([(2, 0, -12), (2, 1, 8), sync]),
            "Incorrect relative movement frame.");
        Check(Encode(new(Protocol.LeftDown)).SequenceEqual([leftDown, sync])
            && Encode(new(Protocol.LeftUp)).SequenceEqual([leftUp, sync]), "Incorrect drag boundaries.");
        Check(Encode(new("click", Button: "left")).SequenceEqual([leftDown, sync, leftUp, sync])
            && Encode(new("click", Button: "double")).SequenceEqual([leftDown, sync, leftUp, sync, leftDown, sync, leftUp, sync])
            && Encode(new("click", Button: "right")).SequenceEqual([(1, 0x111, 1), sync, (1, 0x111, 0), sync]),
            "Clicks need a separate synchronization event after every button transition.");
    })),
    ("one/two finger taps click once; three finger taps do nothing", () => Sync(() =>
    {
        for (int fingers = 1; fingers <= 3; fingers++)
        {
            var (tracker, events) = Track();
            for (int i = 0; i < fingers; i++)
                tracker.Down(10 + i, 20 * i, 0, i * 20);
            for (int i = 0; i < fingers; i++)
            {
                tracker.Up(10 + i, 20 * i + 1, 0, 100 + i * 10);
                Check(events.Count == (fingers < 3 && i == fingers - 1 ? 1 : 0), "Unexpected click.");
            }
            if (fingers < 3)
                Check(events[0].Kind == (fingers == 1 ? GestureKind.LeftClick : GestureKind.DoubleClick),
                    "Wrong click mapping.");
        }
    })),
    ("left hold suppresses taps without stopping movement", () => Sync(() =>
    {
        var (tracker, events) = Track();
        tracker.TapsEnabled = false;
        tracker.Down(1, 0, 0, 0);
        tracker.Up(1, 0, 0, 50);
        tracker.Down(1, 0, 0, 100);
        tracker.Down(2, 0, 20, 110);
        tracker.Up(2, 0, 20, 120);
        tracker.Up(1, 0, 0, 130);
        tracker.Down(1, 0, 0, 200);
        tracker.Move(1, 12, 0);
        tracker.Up(1, 12, 0, 250);
        Check(events.SequenceEqual(new[] { new Gesture(GestureKind.Move, 12, 0) }),
            "Hold emitted a click or lost movement.");
        tracker.TapsEnabled = true;
        tracker.Down(1, 0, 0, 300);
        tracker.Up(1, 0, 0, 350);
        Check(events.Count == 2 && events[1].Kind == GestureKind.LeftClick, "Taps did not resume.");
    })),
    ("drag keeps the full delta and never clicks on lift", () => Sync(() =>
    {
        var (tracker, events) = Track();
        tracker.Down(7, 0, 0, 0);
        tracker.Move(7, 4, 0);
        Check(events.Count == 0, "Tap jitter moved the cursor.");
        tracker.Move(7, 10, 0);
        tracker.Move(7, 16, -3);
        tracker.Up(7, 20, -3, 100);
        Check(events.All(e => e.Kind == GestureKind.Move), "Drag caused a click.");
        Check(events.Sum(e => e.Dx) == 20 && events.Sum(e => e.Dy) == -3, "Lost drag delta.");
    })),
    ("two/three finger movement, four fingers and long press do not click", () => Sync(() =>
    {
        for (int count = 2; count <= 4; count++)
        {
            var (tracker, events) = Track();
            for (int i = 0; i < count; i++)
                tracker.Down(i, 0, i * 20, 0);
            if (count < 4)
                tracker.Move(0, 20, 0);
            for (int i = 0; i < count; i++)
                tracker.Up(i, i == 0 && count < 4 ? 20 : 0, i * 20, 100);
            Check(events.Count == 0, "Unsupported gesture emitted input.");
        }
        var (longPress, longEvents) = Track();
        longPress.Down(1, 0, 0, 0);
        longPress.Up(1, 0, 0, 301);
        Check(longEvents.Count == 0, "Long press clicked.");
    })),
    ("canceled gesture cannot click and the next tap still works", () => Sync(() =>
    {
        var (tracker, events) = Track();
        tracker.Down(1, 0, 0, 0);
        tracker.Cancel();
        tracker.Up(1, 0, 0, 100);
        Check(events.Count == 0, "Canceled touch clicked.");
        tracker.Down(9, 0, 0, 200);
        tracker.Up(9, 0, 0, 300);
        Check(events.Count == 1 && events[0].Kind == GestureKind.LeftClick, "Tracker did not reset.");
    })),
    ("protocol rejects missing/out-of-range input and preserves boundary values", () => Sync(() =>
    {
        foreach (var message in new MouseMessage[]
        {
            new("move", Dx: -256, Dy: 256),
            new("click", Button: "left"), new("click", Button: "double"), new("click", Button: "right")
        })
            Check(Protocol.IsInput(Protocol.Decode(Protocol.Encode(message))), "Valid input rejected.");
        foreach (var message in new MouseMessage[]
        {
            new("move", Dx: 257, Dy: 0), new("move", Dx: 0),
            new("click", Button: "middle"), new("auth"), new("other")
        })
            Check(!Protocol.IsInput(message), "Invalid input accepted.");
    })),
    ("bounded framing rejects oversized/partial messages and supports cancellation", async () =>
    {
        using var limitReader = new StringReader(new string('x', Protocol.MaxLineLength) + "\n");
        Check((await Protocol.ReadLineAsync(limitReader, default))?.Length == Protocol.MaxLineLength,
            "Exact line limit rejected.");
        await ThrowsAsync<InvalidDataException>(() =>
            Protocol.ReadLineAsync(new StringReader(new string('x', Protocol.MaxLineLength + 1)), default));
        await ThrowsAsync<InvalidDataException>(() =>
            Protocol.ReadLineAsync(new StringReader("{"), default));
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await ThrowsAsync<OperationCanceledException>(() =>
            Protocol.ReadLineAsync(new StringReader("x\n"), stop.Token));
    }),
    ("stream handshake can omit the application pairing code", async () =>
    {
        var ready = Protocol.Encode(new("ready", Version: Protocol.Version)) + "\n";
        using var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(ready));
        using var output = new MemoryStream();
        using var client = new MouseConnection(_ => { });
        await client.ConnectAsync(input, output, () => { }, null, default);
        var line = System.Text.Encoding.UTF8.GetString(output.ToArray()).TrimEnd();
        Check(Protocol.Decode(line) == new MouseMessage("auth", Version: Protocol.Version)
            && !line.Contains("\"token\"", StringComparison.Ordinal), "Stream handshake sent a pairing code.");
    }),
    ("TCP rejects unauthenticated input, missing or wrong pairing code and wrong version", () => WithServer(async s =>
    {
        foreach (var message in new MouseMessage[]
        {
            new(Protocol.LeftDown), new("auth", Token: "654FED", Version: Protocol.Version),
            new("auth", Version: Protocol.Version),
            new("auth", Token: Fixture.Token + Fixture.Token, Version: Protocol.Version),
            new("auth", Token: Fixture.Token, Version: Protocol.Version - 1)
        })
        {
            using var peer = await s.OpenAsync();
            await peer.SendAsync(message);
            Check((await peer.ReplyAsync())?.Error == "authentication_failed", "Authentication bypass.");
        }
        Check(s.Input.Events.IsEmpty, "Unauthenticated mouse event reached the sink.");
    })),
    ("authenticated network input reaches sink in order; heartbeat works", () => WithServer(async s =>
    {
        using var peer = await s.AuthenticateAsync();
        MouseMessage[] commands =
        [
            new("move", Dx: -256, Dy: 256),
            new("click", Button: "left"),
            new("click", Button: "double"),
            new("click", Button: "right")
        ];
        foreach (var command in commands)
            await peer.SendAsync(command);
        await peer.SendAsync(new("ping"));
        Check((await peer.ReplyAsync())?.Type == "pong", "Heartbeat failed.");
        Check(s.Input.Events.SequenceEqual(commands), "Input order/content changed.");
    })),
    ("second controller is blocked and disconnect releases control", () => WithServer(async s =>
    {
        using (var first = await s.AuthenticateAsync())
        {
            using var second = await s.OpenAsync();
            await second.SendAsync(new("auth", Token: Fixture.Token, Version: Protocol.Version));
            Check((await second.ReplyAsync())?.Error == "controller_busy", "Two controllers admitted.");
        }
        await s.WaitForReleaseAsync();
        using var next = await s.AuthenticateAsync();
    })),
    ("invalid input disconnects without injecting and releases control", () => WithServer(async s =>
    {
        using (var peer = await s.AuthenticateAsync())
        {
            await peer.SendAsync(new("move", Dx: 257, Dy: 0));
            Check((await peer.ReplyAsync())?.Error == "invalid_input", "Invalid delta accepted.");
            Check(await peer.ReplyAsync() is null, "Invalid-input connection stayed open.");
        }
        Check(s.Input.Events.IsEmpty, "Invalid input injected.");
        await s.WaitForReleaseAsync();
        using var next = await s.AuthenticateAsync();
    })),
    ("malformed JSON and oversized network frame cannot inject", () => WithServer(async s =>
    {
        foreach (string line in new[] { "{", new string('x', Protocol.MaxLineLength + 1) })
        {
            using var peer = await s.AuthenticateAsync();
            await peer.RawAsync(line + "\n");
            Check(await peer.ReplyAsync() is null, "Malformed connection not closed.");
            await s.WaitForReleaseAsync();
        }
        Check(s.Input.Events.IsEmpty, "Malformed frame injected.");
    })),
    ("500 message/second limit closes a flooding controller", () => WithServer(async s =>
    {
        using var peer = await s.AuthenticateAsync();
        string packet = Protocol.Encode(new("move", Dx: 1, Dy: 0)) + "\n";
        await peer.RawAsync(string.Concat(Enumerable.Repeat(packet, 501)));
        Check((await peer.ReplyAsync())?.Error == "rate_limit", "Flood was not rejected.");
        Check(s.Input.Events.Count == 500, $"Expected 500 inputs, got {s.Input.Events.Count}.");
    })),
    ("five failed pairing attempts trigger global cooldown", () => WithServer(async s =>
    {
        for (int i = 0; i < 5; i++)
        {
            using var peer = await s.OpenAsync();
            await peer.SendAsync(new("auth", Token: "bad", Version: Protocol.Version));
            Check((await peer.ReplyAsync())?.Error == "authentication_failed", "Wrong failure response.");
        }
        using var blocked = await s.OpenAsync();
        Check((await blocked.ReplyAsync())?.Error == "pairing_throttled", "Cooldown did not apply.");
    })),
    ("Android transport sends ordered hold, split moves, release and right click", () => WithServer(async s =>
    {
        using var client = new MouseConnection(_ => { });
        using var stop = new CancellationTokenSource();
        await client.ConnectAsync(IPAddress.Loopback, s.Port, Fixture.Token, stop.Token);
        Task running = client.RunAsync(stop.Token);
        try
        {
            client.SetLeftButton(true);
            client.Send(new(GestureKind.Move, 300, -300));
            for (int i = 0; i < 3; i++)
                client.Send(new(GestureKind.Move, 0.4f, 0));
            client.SetLeftButton(false);
            client.ClickRight();
            client.Send(new(GestureKind.LeftClick));
            client.Send(new(GestureKind.DoubleClick));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            while (s.Input.Events.Count < 8)
                await Task.Delay(5, timeout.Token);
            var events = s.Input.Events.ToArray();
            Check(events.Select(e => e.Type).SequenceEqual(
                new[] { Protocol.LeftDown, "move", "move", "move", Protocol.LeftUp, "click", "click", "click" }),
                "Unexpected input order.");
            Check(events.All(Protocol.IsInput), "Client sent invalid mouse input.");
            Check(events.Sum(e => e.Dx ?? 0) == 301 && events.Sum(e => e.Dy ?? 0) == -300,
                "Client lost fractional or split movement.");
            Check(events.Skip(5).Select(e => e.Button).SequenceEqual(new[] { "right", "left", "double" }),
                "Client click mapping or ordering changed.");
        }
        finally
        {
            await stop.CancelAsync();
            await ThrowsAsync<OperationCanceledException>(() => running);
        }
        await s.WaitForReleaseAsync();
        using var next = await s.AuthenticateAsync();
    })),
    ("stream transport authenticates, shares the controller slot and releases on close", () => WithServer(async s =>
    {
        using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(IPAddress.Loopback, s.Port);
        using var input = new NetworkStream(socket, FileAccess.Read);
        using var output = new NetworkStream(socket, FileAccess.Write);
        using var client = new MouseConnection(_ => { });
        await client.ConnectAsync(input, output, socket.Dispose, Fixture.Token, default);
        using var contender = await s.OpenAsync();
        await contender.SendAsync(new("auth", Token: Fixture.Token, Version: Protocol.Version));
        Check((await contender.ReplyAsync())?.Error == "controller_busy", "Stream did not acquire control.");

        Task running = client.RunAsync(default);
        client.SetLeftButton(true);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            while (s.Input.Events.IsEmpty)
                await Task.Delay(5, timeout.Token);
        }
        finally
        {
            client.Dispose();
        }
        try { await running; }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
        await s.WaitForReleaseAsync();
        Check(s.Input.Events.Select(e => e.Type).SequenceEqual(new[] { Protocol.LeftDown, Protocol.LeftUp }),
            "Stream disconnect did not release the held button.");
    })),
    ("Android transport surfaces pairing failures and queue backpressure", () => WithServer(async s =>
    {
        using var client = new MouseConnection(_ => { });
        await ThrowsAsync<IOException>(() =>
            client.ConnectAsync(IPAddress.Loopback, s.Port, "bad", default));
        using var queued = new MouseConnection(_ => { });
        for (int i = 0; i < 128; i++)
            queued.Send(new(GestureKind.LeftClick));
        await ThrowsAsync<IOException>(() => Sync(() => queued.Send(new(GestureKind.LeftClick))));
    })),
    ("disconnect while holding releases the left button before another controller", () => WithServer(async s =>
    {
        using (var peer = await s.AuthenticateAsync())
        {
            await peer.SendAsync(new(Protocol.LeftDown));
            await peer.SendAsync(new(Protocol.LeftDown));
            await peer.SendAsync(new("ping"));
            Check((await peer.ReplyAsync())?.Type == "pong", "Heartbeat failed.");
        }
        await s.WaitForReleaseAsync();
        using var next = await s.AuthenticateAsync();
        Check(s.Input.Events.Select(e => e.Type).SequenceEqual(new[] { Protocol.LeftDown, Protocol.LeftUp }),
            "Button was not pressed and released exactly once.");
    })),
    ("server shutdown releases a held left button and closes the socket promptly", async () =>
    {
        await using var fixture = await Fixture.StartAsync();
        using var peer = await fixture.AuthenticateAsync();
        await peer.SendAsync(new(Protocol.LeftDown));
        await peer.SendAsync(new("ping"));
        Check((await peer.ReplyAsync())?.Type == "pong", "Heartbeat failed.");
        await fixture.StopAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Check(fixture.Input.Events.Select(e => e.Type).SequenceEqual(new[] { Protocol.LeftDown, Protocol.LeftUp }),
            "Shutdown left the button held.");
        Check(await peer.ReplyAsync() is null, "Shutdown did not close the socket.");
    })
};

int failures = 0;
foreach (var (name, run) in tests)
{
    try
    {
        await run().WaitAsync(TimeSpan.FromSeconds(10));
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception ex)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {name}\n{ex}");
    }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} tests passed.");
return failures == 0 ? 0 : 1;

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

static Task Sync(Action action) { action(); return Task.CompletedTask; }

static (TouchGestureTracker Tracker, List<Gesture> Events) Track()
{
    var tracker = new TouchGestureTracker();
    var events = new List<Gesture>();
    tracker.Recognized += events.Add;
    return (tracker, events);
}

static async Task ThrowsAsync<T>(Func<Task> action) where T : Exception
{
    try { await action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}.");
}

static async Task WithServer(Func<Fixture, Task> test)
{
    await using var fixture = await Fixture.StartAsync();
    await test(fixture);
}

sealed class RecordingInput : IMouseInput
{
    public ConcurrentQueue<MouseMessage> Events { get; } = new();
    public void Apply(MouseMessage message) => Events.Enqueue(message);
}

sealed class Fixture : IAsyncDisposable
{
    public const string Token = "123ABC";
    public RecordingInput Input { get; } = new();
    public int Port => server.BoundPort;
    private readonly CancellationTokenSource stop = new();
    private readonly ConcurrentQueue<string> logs = new();
    private MouseServer server = null!;
    private Task running = null!;
    private int releasesObserved;

    public static async Task<Fixture> StartAsync()
    {
        var fixture = new Fixture();
        fixture.server = new MouseServer(
            IPAddress.Loopback, 0, Token, fixture.Input, fixture.logs.Enqueue);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.running = fixture.server.RunAsync(() => started.SetResult(), fixture.stop.Token);
        await started.Task;
        return fixture;
    }

    public async Task<Peer> OpenAsync()
    {
        var tcp = new TcpClient { NoDelay = true };
        await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
        return new Peer(tcp);
    }

    public async Task<Peer> AuthenticateAsync()
    {
        var peer = await OpenAsync();
        try
        {
            await peer.SendAsync(new("auth", Token: Token, Version: Protocol.Version));
            if ((await peer.ReplyAsync())?.Type != "ready")
                throw new InvalidOperationException("Controller not ready.");
            return peer;
        }
        catch { peer.Dispose(); throw; }
    }

    public async Task WaitForReleaseAsync()
    {
        int target = ++releasesObserved;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (logs.Count(l => l.StartsWith("Controller disconnected:")) < target)
            await Task.Delay(5, timeout.Token);
    }

    public async Task StopAsync()
    {
        await stop.CancelAsync();
        await running;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        stop.Dispose();
    }
}

sealed class Peer : IDisposable
{
    private readonly TcpClient client;
    private readonly StreamReader reader;
    private readonly StreamWriter writer;

    public Peer(TcpClient client)
    {
        this.client = client;
        reader = Protocol.CreateReader(client.GetStream());
        writer = Protocol.CreateWriter(client.GetStream());
    }

    public Task SendAsync(MouseMessage message) => writer.WriteLineAsync(Protocol.Encode(message));
    public Task RawAsync(string text) => writer.WriteAsync(text);

    public async Task<MouseMessage?> ReplyAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var line = await Protocol.ReadLineAsync(reader, timeout.Token);
        return line is null ? null : Protocol.Decode(line);
    }

    public void Dispose()
    {
        writer.Dispose();
        reader.Dispose();
        client.Dispose();
    }
}
