using System.ComponentModel;
using System.Runtime.InteropServices;
using VirtualMouse.Core;

namespace VirtualMouse.Server;

public interface IMouseInput
{
    void Apply(MouseMessage message);
}

public sealed class LoggingMouseInput : IMouseInput
{
    public void Apply(MouseMessage message) =>
        Console.WriteLine($"INPUT {Protocol.Encode(message)}");
}

public sealed class WindowsMouseInput : IMouseInput
{
    private const uint Move = 0x0001;
    private const uint LeftDown = 0x0002;
    private const uint LeftUp = 0x0004;
    private const uint RightDown = 0x0008;
    private const uint RightUp = 0x0010;

    public void Apply(MouseMessage message)
    {
        Input[] inputs = message.Type switch
        {
            "move" => [Create(Move, message.Dx!.Value, message.Dy!.Value)],
            Protocol.LeftDown => [Create(LeftDown)],
            Protocol.LeftUp => [Create(LeftUp)],
            "click" when message.Button == "left" =>
                [Create(LeftDown), Create(LeftUp)],
            "click" when message.Button == "double" =>
                [Create(LeftDown), Create(LeftUp), Create(LeftDown), Create(LeftUp)],
            "click" when message.Button == "right" =>
                [Create(RightDown), Create(RightUp)],
            _ => throw new InvalidDataException("Invalid mouse input.")
        };
        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        if (sent != inputs.Length)
        {
            int error = Marshal.GetLastWin32Error();
            // A partial injection must not leave a button held down.
            Input[] release = [Create(LeftUp), Create(RightUp)];
            SendInput((uint)release.Length, release, Marshal.SizeOf<Input>());
            throw new IOException(
                $"SendInput inserted {sent}/{inputs.Length} events (Win32 {error}: "
                + $"{new Win32Exception(error).Message}). "
                + "Windows may block input into an elevated or secure desktop.");
        }
    }

    private static Input Create(uint flags, int dx = 0, int dy = 0) => new()
    {
        Type = 0,
        Data = new InputUnion
        {
            Mouse = new MouseInput { Dx = dx, Dy = dy, Flags = flags }
        }
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(
        uint count, [In] Input[] inputs, int size);
}
