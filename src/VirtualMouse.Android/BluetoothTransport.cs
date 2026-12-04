using Android.Bluetooth;
using Java.Util;
using VirtualMouse.Core;

namespace VirtualMouse.Android;

internal sealed class BluetoothTransport(BluetoothSocket socket) : IDisposable
{
    private int closed;

    public static BluetoothTransport Create(BluetoothDevice device)
    {
        using var serviceId = UUID.FromString(Protocol.BluetoothServiceId);
        return new BluetoothTransport(device.CreateRfcommSocketToServiceRecord(serviceId)
            ?? throw new MouseConnectionException(
                MouseErrorCode.BluetoothCreateFailed,
                "Unable to create Bluetooth RFCOMM socket."));
    }

    public async Task ConnectAsync(MouseConnection connection, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using (timeout.Token.Register(Close))
        {
            try
            {
                await Task.Run(socket.Connect, timeout.Token);
                timeout.Token.ThrowIfCancellationRequested();
            }
            catch (Exception ex) when (ex is Java.IO.IOException or Java.Lang.SecurityException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (timeout.IsCancellationRequested)
                {
                    throw new MouseConnectionException(
                        MouseErrorCode.BluetoothTimeout,
                        "Bluetooth connection timed out.",
                        innerException: ex);
                }

                throw new MouseConnectionException(
                    MouseErrorCode.BluetoothConnectFailed,
                    $"Failed to connect to Bluetooth RFCOMM service: {ex.Message}",
                    detail: ex.Message,
                    innerException: ex);
            }
        }

        await connection.ConnectAsync(
            socket.InputStream ?? throw new MouseConnectionException(
                MouseErrorCode.BluetoothStreamFailed,
                "Unable to open Bluetooth input stream."),
            socket.OutputStream ?? throw new MouseConnectionException(
                MouseErrorCode.BluetoothStreamFailed,
                "Unable to open Bluetooth output stream."),
            Close, null, cancellationToken);
    }

    private void Close()
    {
        if (Interlocked.Exchange(ref closed, 1) != 0)
            return;
        try { socket.Close(); }
        catch (Java.IO.IOException ex)
        {
            global::Android.Util.Log.Warn("VirtualMouse", $"Bluetooth close: {ex.Message}");
        }
    }

    public void Dispose()
    {
        Close();
        socket.Dispose();
    }
}
