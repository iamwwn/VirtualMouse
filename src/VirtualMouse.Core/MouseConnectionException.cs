namespace VirtualMouse.Core;

public enum MouseErrorCode
{
    ProtocolMismatch,
    SendQueueFull,
    UnexpectedMessage,
    ConnectionClosed,
    AuthenticationFailed,
    ControllerBusy,
    PairingThrottled,
    RateLimit,
    InvalidInput,
    ServerError,
    BluetoothCreateFailed,
    BluetoothTimeout,
    BluetoothConnectFailed,
    BluetoothStreamFailed
}

public sealed class MouseConnectionException : IOException
{
    public MouseErrorCode Code { get; }
    public string? Detail { get; }

    public MouseConnectionException(MouseErrorCode code, string message, string? detail = null, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
        Detail = detail;
    }
}
