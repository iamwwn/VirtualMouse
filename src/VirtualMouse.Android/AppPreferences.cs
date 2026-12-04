using Android.Content;
using VirtualMouse.Core;

namespace VirtualMouse.Android;

internal static class AppPreferences
{
    private const string PrefsName = "virtual_mouse_prefs";
    private const string KeyLanguage = "language";
    private const string KeyTransportMode = "transport_mode";
    private const string KeyHost = "host";
    private const string KeyPort = "port";
    private const string KeyBluetoothAddress = "bt_address";
    private const string KeyBluetoothName = "bt_name";
    private const string KeySensitivity = "sensitivity";
    private const string KeyHandedness = "handedness";

    public const string LanguageSystem = "system";
    public const string LanguageEnglish = "en";
    public const string LanguageChinese = "zh";

    private static ISharedPreferences? Open(Context context) =>
        context.GetSharedPreferences(PrefsName, FileCreationMode.Private);

    public static string GetLanguage(Context context) =>
        Open(context)?.GetString(KeyLanguage, LanguageSystem) ?? LanguageSystem;

    public static void SetLanguage(Context context, string language) =>
        Open(context)?.Edit()?.PutString(KeyLanguage, language)?.Apply();

    public static TransportMode GetTransportMode(Context context) =>
        (TransportMode)(Open(context)?.GetInt(KeyTransportMode, (int)TransportMode.Network) ?? 0);

    public static void SetTransportMode(Context context, TransportMode mode) =>
        Open(context)?.Edit()?.PutInt(KeyTransportMode, (int)mode)?.Apply();

    public static string GetHost(Context context) =>
        Open(context)?.GetString(KeyHost, "") ?? "";

    public static int GetPort(Context context) =>
        Open(context)?.GetInt(KeyPort, Protocol.DefaultPort) ?? Protocol.DefaultPort;

    public static void SaveNetworkEndpoint(Context context, string host, int port) =>
        Open(context)?.Edit()?
            .PutString(KeyHost, host)?
            .PutInt(KeyPort, port)?
            .Apply();

    public static string GetBluetoothAddress(Context context) =>
        Open(context)?.GetString(KeyBluetoothAddress, "") ?? "";

    public static string GetBluetoothName(Context context) =>
        Open(context)?.GetString(KeyBluetoothName, "") ?? "";

    public static void SaveBluetoothDevice(Context context, string address, string name) =>
        Open(context)?.Edit()?
            .PutString(KeyBluetoothAddress, address)?
            .PutString(KeyBluetoothName, name)?
            .Apply();

    public static int GetSensitivityProgress(Context context) =>
        Open(context)?.GetInt(KeySensitivity, ConnectionValidator.DefaultSensitivityProgress)
            ?? ConnectionValidator.DefaultSensitivityProgress;

    public static void SetSensitivityProgress(Context context, int progress) =>
        Open(context)?.Edit()?.PutInt(KeySensitivity, progress)?.Apply();

    public static Handedness GetHandedness(Context context) =>
        (Handedness)(Open(context)?.GetInt(KeyHandedness, (int)Handedness.Right) ?? (int)Handedness.Right);

    public static void SetHandedness(Context context, Handedness handedness) =>
        Open(context)?.Edit()?.PutInt(KeyHandedness, (int)handedness)?.Apply();
}
