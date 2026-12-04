using Android.Content;
using VirtualMouse.Core;

namespace VirtualMouse.Android;

internal static class ErrorLocalizer
{
    public static string Format(Context context, Exception exception)
    {
        if (exception is MouseConnectionException mouseEx)
        {
            return mouseEx.Code switch
            {
                MouseErrorCode.ProtocolMismatch => context.GetString(Resource.String.err_protocol_mismatch)!,
                MouseErrorCode.SendQueueFull => context.GetString(Resource.String.err_send_queue_full)!,
                MouseErrorCode.UnexpectedMessage => context.GetString(Resource.String.err_unexpected_message)!,
                MouseErrorCode.ConnectionClosed => context.GetString(Resource.String.err_connection_closed)!,
                MouseErrorCode.AuthenticationFailed => context.GetString(Resource.String.err_auth_failed)!,
                MouseErrorCode.ControllerBusy => context.GetString(Resource.String.err_controller_busy)!,
                MouseErrorCode.PairingThrottled => context.GetString(Resource.String.err_pairing_throttled)!,
                MouseErrorCode.RateLimit => context.GetString(Resource.String.err_rate_limit)!,
                MouseErrorCode.InvalidInput => context.GetString(Resource.String.err_invalid_input)!,
                MouseErrorCode.ServerError => context.GetString(Resource.String.err_server, new Java.Lang.String(mouseEx.Detail ?? ""))!,
                MouseErrorCode.BluetoothCreateFailed => context.GetString(Resource.String.err_bt_create)!,
                MouseErrorCode.BluetoothTimeout => context.GetString(Resource.String.err_bt_timeout)!,
                MouseErrorCode.BluetoothConnectFailed => context.GetString(Resource.String.err_bt_connect, new Java.Lang.String(mouseEx.Detail ?? ""))!,
                MouseErrorCode.BluetoothStreamFailed => context.GetString(Resource.String.err_bt_stream)!,
                _ => mouseEx.Message
            };
        }

        return exception.Message;
    }
}
