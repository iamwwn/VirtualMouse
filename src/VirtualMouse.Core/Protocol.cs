using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VirtualMouse.Core;

public sealed record MouseMessage(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("token")] string? Token = null,
    [property: JsonPropertyName("version")] int? Version = null,
    [property: JsonPropertyName("dx")] int? Dx = null,
    [property: JsonPropertyName("dy")] int? Dy = null,
    [property: JsonPropertyName("button")] string? Button = null,
    [property: JsonPropertyName("error")] string? Error = null);

public static class Protocol
{
    public const int Version = 2;
    public const string BluetoothServiceId = "45e87369-104d-4949-bcc4-61a4ac5d0817";
    public const string LeftDown = "left_down";
    public const string LeftUp = "left_up";
    public const int DefaultPort = 49527;
    public const int MaxLineLength = 256;
    public const int MaxDelta = 256;
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(15);

    public static string Encode(MouseMessage message) =>
        JsonSerializer.Serialize(message, ProtocolJsonContext.Default.MouseMessage);

    public static MouseMessage Decode(string line)
    {
        var message = JsonSerializer.Deserialize(line, ProtocolJsonContext.Default.MouseMessage);
        if (message is null || string.IsNullOrEmpty(message.Type))
            throw new InvalidDataException("A message type is required.");
        return message;
    }

    public static bool IsInput(MouseMessage message) => message.Type switch
    {
        "move" => message.Dx is >= -MaxDelta and <= MaxDelta
            && message.Dy is >= -MaxDelta and <= MaxDelta,
        "click" => message.Button is "left" or "double" or "right",
        LeftDown or LeftUp => true,
        _ => false
    };

    public static StreamReader CreateReader(Stream stream) =>
        new(stream, new UTF8Encoding(false, true), false, 1024, leaveOpen: true);

    public static StreamWriter CreateWriter(Stream stream) =>
        new(stream, new UTF8Encoding(false), 1024, leaveOpen: true)
        {
            AutoFlush = true,
            NewLine = "\n"
        };

    public static async Task<string?> ReadLineAsync(
        TextReader reader, CancellationToken cancellationToken)
    {
        var buffer = new char[1];
        var line = new StringBuilder();
        while (await reader.ReadAsync(buffer.AsMemory(), cancellationToken) != 0)
        {
            if (buffer[0] == '\n')
                return line.ToString();
            if (line.Length == MaxLineLength)
                throw new InvalidDataException("Message exceeds the line length limit.");
            line.Append(buffer[0]);
        }

        if (line.Length != 0)
            throw new InvalidDataException("Connection ended in the middle of a message.");
        return null;
    }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(MouseMessage))]
internal partial class ProtocolJsonContext : JsonSerializerContext;
