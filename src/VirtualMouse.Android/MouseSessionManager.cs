using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Android.Bluetooth;
using Android.Content;
using Android.OS;
using VirtualMouse.Core;

namespace VirtualMouse.Android;

internal enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected
}

internal enum DisconnectReason
{
    None,
    Manual,
    Paused,
    Error
}

internal sealed class MouseSessionManager
{
    public static MouseSessionManager Instance { get; } = new();

    private readonly Handler mainHandler = new(Looper.MainLooper!);
    private MouseConnection? connection;
    private BluetoothTransport? bluetooth;
    private CancellationTokenSource? session;
    private int startedActivities;
    private bool suppressNextStopDisconnect;

    private MouseSessionManager() { }

    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;
    public DisconnectReason LastDisconnectReason { get; private set; } = DisconnectReason.None;
    public Exception? LastError { get; private set; }
    public string? TargetLabel { get; private set; }
    public bool LeftHeld { get; private set; }

    public event Action? StateChanged;

    public void OnActivityStarted()
    {
        startedActivities++;
    }

    public void SuppressNextStopDisconnect()
    {
        suppressNextStopDisconnect = true;
    }

    public void OnActivityStopped(bool isChangingConfigurations)
    {
        startedActivities = Math.Max(0, startedActivities - 1);
        if (startedActivities > 0)
            return;

        if (suppressNextStopDisconnect || isChangingConfigurations)
        {
            suppressNextStopDisconnect = false;
            return;
        }

        if (State != ConnectionState.Disconnected)
        {
            Disconnect(DisconnectReason.Paused);
        }
    }

    public Task<bool> ConnectNetworkAsync(IPAddress ip, int port, string pairingCode)
    {
        string target = $"Wi-Fi {ip}:{port}";
        return ConnectCoreAsync(target, (conn, ct) => conn.ConnectAsync(ip, port, pairingCode, ct), null);
    }

    public Task<bool> ConnectBluetoothAsync(BluetoothDevice device, string displayName)
    {
        string target = $"Bluetooth · {displayName}";
        return ConnectCoreAsync(
            target,
            async (conn, ct) =>
            {
                var transport = BluetoothTransport.Create(device);
                bluetooth = transport;
                await transport.ConnectAsync(conn, ct);
            },
            null);
    }

    private async Task<bool> ConnectCoreAsync(
        string targetLabel,
        Func<MouseConnection, CancellationToken, Task> connectAction,
        Action? onConnected)
    {
        DisconnectInternal(DisconnectReason.Manual, null, notify: false);

        var currentSession = new CancellationTokenSource();
        var currentConnection = new MouseConnection(
            message => global::Android.Util.Log.Debug("VirtualMouse", message));

        session = currentSession;
        connection = currentConnection;
        TargetLabel = targetLabel;
        State = ConnectionState.Connecting;
        LastDisconnectReason = DisconnectReason.None;
        LastError = null;
        LeftHeld = false;
        NotifyStateChanged();

        try
        {
            await connectAction(currentConnection, currentSession.Token);
            if (session != currentSession)
            {
                CleanupSession(currentSession, currentConnection, bluetooth);
                return false;
            }

            State = ConnectionState.Connected;
            onConnected?.Invoke();
            NotifyStateChanged();

            _ = RunLoopAsync(currentSession, currentConnection, bluetooth);
            return true;
        }
        catch (System.OperationCanceledException) when (currentSession.IsCancellationRequested)
        {
            CleanupIfCurrent(currentSession, currentConnection, bluetooth, DisconnectReason.Manual, null);
            return false;
        }
        catch (Exception ex) when (IsConnectionException(ex))
        {
            if (!currentSession.IsCancellationRequested)
                global::Android.Util.Log.Warn("VirtualMouse", ex.ToString());
            CleanupIfCurrent(currentSession, currentConnection, bluetooth, DisconnectReason.Error, ex);
            return false;
        }
    }

    private async Task RunLoopAsync(
        CancellationTokenSource currentSession,
        MouseConnection currentConnection,
        BluetoothTransport? currentBluetooth)
    {
        try
        {
            await currentConnection.RunAsync(currentSession.Token);
            CleanupIfCurrent(currentSession, currentConnection, currentBluetooth, DisconnectReason.Manual, null);
        }
        catch (System.OperationCanceledException) when (currentSession.IsCancellationRequested)
        {
            CleanupIfCurrent(currentSession, currentConnection, currentBluetooth, DisconnectReason.Manual, null);
        }
        catch (Exception ex) when (IsConnectionException(ex))
        {
            if (!currentSession.IsCancellationRequested)
                global::Android.Util.Log.Warn("VirtualMouse", ex.ToString());
            CleanupIfCurrent(currentSession, currentConnection, currentBluetooth, DisconnectReason.Error, ex);
        }
    }

    public void Disconnect(DisconnectReason reason = DisconnectReason.Manual, Exception? error = null)
    {
        DisconnectInternal(reason, error, notify: true);
    }

    private void DisconnectInternal(DisconnectReason reason, Exception? error, bool notify)
    {
        var previousSession = session;
        var previousConnection = connection;
        var previousBluetooth = bluetooth;

        session = null;
        connection = null;
        bluetooth = null;

        try { previousSession?.Cancel(); } catch { }
        previousConnection?.Dispose();
        previousBluetooth?.Dispose();
        previousSession?.Dispose();

        State = ConnectionState.Disconnected;
        LastDisconnectReason = reason;
        LastError = error;
        LeftHeld = false;
        TargetLabel = null;

        if (notify)
            NotifyStateChanged();
    }

    private void CleanupIfCurrent(
        CancellationTokenSource currentSession,
        MouseConnection currentConnection,
        BluetoothTransport? currentBluetooth,
        DisconnectReason reason,
        Exception? error)
    {
        CleanupSession(currentSession, currentConnection, currentBluetooth);
        if (session == currentSession)
        {
            session = null;
            connection = null;
            bluetooth = null;
            State = ConnectionState.Disconnected;
            LastDisconnectReason = reason;
            LastError = error;
            LeftHeld = false;
            TargetLabel = null;
            NotifyStateChanged();
        }
    }

    private static void CleanupSession(
        CancellationTokenSource currentSession,
        MouseConnection currentConnection,
        BluetoothTransport? currentBluetooth)
    {
        currentConnection.Dispose();
        currentBluetooth?.Dispose();
        currentSession.Dispose();
    }

    public void SendGesture(Gesture gesture)
    {
        if (State != ConnectionState.Connected || connection is not { } current)
            return;
        try
        {
            current.Send(gesture);
        }
        catch (IOException ex)
        {
            HandleSendError(ex);
        }
    }

    public void ToggleLeftHold()
    {
        if (State != ConnectionState.Connected || connection is not { } current)
            return;
        try
        {
            bool nextHeld = !LeftHeld;
            current.SetLeftButton(nextHeld);
            LeftHeld = nextHeld;
            NotifyStateChanged();
        }
        catch (IOException ex)
        {
            HandleSendError(ex);
        }
    }

    public void ReleaseLeftHold()
    {
        if (!LeftHeld || State != ConnectionState.Connected || connection is not { } current)
            return;
        try
        {
            current.SetLeftButton(false);
            LeftHeld = false;
            NotifyStateChanged();
        }
        catch (IOException ex)
        {
            HandleSendError(ex);
        }
    }

    public void ClickRight()
    {
        if (State != ConnectionState.Connected || connection is not { } current)
            return;
        try
        {
            if (LeftHeld)
            {
                current.SetLeftButton(false);
                LeftHeld = false;
                NotifyStateChanged();
            }
            current.ClickRight();
        }
        catch (IOException ex)
        {
            HandleSendError(ex);
        }
    }

    public string FormatStatus(Context context, bool includeHintWhenDisconnected)
    {
        return State switch
        {
            ConnectionState.Connecting => context.GetString(Resource.String.status_connecting)!,
            ConnectionState.Connected => string.IsNullOrEmpty(TargetLabel)
                ? context.GetString(Resource.String.status_connected)!
                : context.GetString(Resource.String.status_connected_target, new Java.Lang.String(TargetLabel))!,
            _ => LastDisconnectReason switch
            {
                DisconnectReason.Paused => context.GetString(Resource.String.status_paused)!,
                DisconnectReason.Error when LastError is not null =>
                    context.GetString(Resource.String.status_disconnected_reason, new Java.Lang.String(ErrorLocalizer.Format(context, LastError)))!,
                _ => context.GetString(includeHintWhenDisconnected
                    ? Resource.String.status_disconnected_hint
                    : Resource.String.status_disconnected)!
            }
        };
    }

    private void HandleSendError(IOException ex)
    {
        global::Android.Util.Log.Warn("VirtualMouse", ex.ToString());
        Disconnect(DisconnectReason.Error, ex);
    }

    private void NotifyStateChanged()
    {
        mainHandler.Post(() => StateChanged?.Invoke());
    }

    private static bool IsConnectionException(Exception ex) =>
        ex is IOException or InvalidDataException or SocketException
            or System.OperationCanceledException or JsonException or ObjectDisposedException
            or System.Text.DecoderFallbackException or Java.IO.IOException or Java.Lang.SecurityException;
}
