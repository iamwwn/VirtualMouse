using System.Net;
using System.Net.Sockets;

namespace VirtualMouse.Core;

public enum TransportMode
{
    Network = 0,
    Bluetooth = 1
}

public enum Handedness
{
    Right = 0,
    Left = 1
}

public static class ConnectionValidator
{
    public const int MinPort = 1024;
    public const int MaxPort = 65535;
    public const int PairingCodeLength = 6;
    public const int DefaultSensitivityProgress = 18;
    public const int MaxSensitivityProgress = 25;

    public static bool TryParseNetworkEndpoint(string? host, string? portText, out IPAddress? ip, out int port)
    {
        ip = null;
        port = 0;
        var trimmedHost = host?.Trim() ?? "";
        if (!IPAddress.TryParse(trimmedHost, out var parsedIp)
            || parsedIp.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        if (!int.TryParse(portText?.Trim(), out int parsedPort)
            || parsedPort is < MinPort or > MaxPort)
        {
            return false;
        }

        ip = parsedIp;
        port = parsedPort;
        return true;
    }

    public static bool TryNormalizePairingCode(string? code, out string normalized)
    {
        normalized = code?.Trim().ToUpperInvariant() ?? "";
        if (normalized.Length != PairingCodeLength)
            return false;

        foreach (char c in normalized)
        {
            if (!Uri.IsHexDigit(c))
                return false;
        }

        return true;
    }

    public static float ProgressToSensitivity(int progress) =>
        0.5f + Math.Clamp(progress, 0, MaxSensitivityProgress) / 10f;
}
