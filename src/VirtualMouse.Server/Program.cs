using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using VirtualMouse.Core;
using VirtualMouse.Server;

int port = Protocol.DefaultPort;
bool dryRun = false;
bool enableBluetooth = false;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--dry-run")
        dryRun = true;
    else if (args[i] == "--bluetooth")
        enableBluetooth = true;
    else if (args[i] == "--port" && i + 1 < args.Length
        && int.TryParse(args[++i], out int parsed) && parsed is >= 1024 and <= 65535)
        port = parsed;
    else
    {
        Console.Error.WriteLine("Usage: VirtualMouse.Server [--port 1024..65535] [--bluetooth] [--dry-run]");
        return 2;
    }
}

if (enableBluetooth && !OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("Bluetooth RFCOMM is Windows-only. On Linux, connect by IP.");
    return 2;
}

if (!dryRun && !OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
{
    Console.Error.WriteLine("Mouse control is supported on Windows and Linux only.");
    return 2;
}

string token = ServerInfo.CreatePairingCode();
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

try
{
    using var sigterm = OperatingSystem.IsLinux()
        ? PosixSignalRegistration.Create(PosixSignal.SIGTERM, context => { context.Cancel = true; stop.Cancel(); })
        : null;
    using var linuxInput = !dryRun && OperatingSystem.IsLinux() ? new LinuxMouseInput() : null;
    IMouseInput input = dryRun ? new LoggingMouseInput() : linuxInput is not null ? linuxInput : new WindowsMouseInput();
    var server = new MouseServer(IPAddress.Any, port, token, input, Console.WriteLine);
    await server.RunAsync(() =>
    {
        Console.WriteLine($"Virtual Mouse / {(OperatingSystem.IsLinux() ? "Linux " : OperatingSystem.IsWindows() ? "Windows " : "")}LAN server");
        Console.WriteLine($"Pairing code: {token}");
        Console.WriteLine($"TCP port: {port} | Ctrl+C to stop");
        Console.WriteLine("Use only on a trusted private LAN. Traffic is not encrypted.");
        if (dryRun)
            Console.WriteLine("DRY RUN: mouse input is logged, not injected.");
        foreach (var address in ServerInfo.GetLocalAddresses())
            Console.WriteLine($"Connect to: {address}:{port}");
        Console.WriteLine("Listening.");
    }, stop.Token, enableBluetooth);
    return 0;
}
catch (Exception ex) when (ex is SocketException or IOException or PlatformNotSupportedException)
{
    Console.Error.WriteLine($"Server failed: {ex.Message}");
    return 1;
}
