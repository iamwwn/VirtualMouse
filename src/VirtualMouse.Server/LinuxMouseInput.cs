using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using VirtualMouse.Core;

namespace VirtualMouse.Server;

internal sealed class LinuxMouseInput : IMouseInput, IDisposable
{
    private const string DevicePath = "/dev/uinput";
    private const ushort EvKey = 1, EvRel = 2;
    private const ushort RelX = 0, RelY = 1, BtnLeft = 0x110, BtnRight = 0x111;
    // Linux UAPI requests on x64 and arm64; UI_DEV_SETUP takes a 92-byte uinput_setup.
    private const uint UiSetEvBit = 0x40045564, UiSetKeyBit = 0x40045565, UiSetRelBit = 0x40045566;
    private const uint UiDevSetup = 0x405c5503, UiDevCreate = 0x5501;
    private const int Interrupted = 4;
    private readonly SafeFileHandle device;

    public unsafe LinuxMouseInput()
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
            throw new PlatformNotSupportedException("Linux mouse input requires Linux x64 or ARM64.");

        try
        {
            device = File.OpenHandle(DevicePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Cannot open {DevicePath}: {ex.Message} Check that uinput is loaded and the current user can write to the device.", ex);
        }

        try
        {
            Configure(UiSetEvBit, EvKey);
            Configure(UiSetEvBit, EvRel);
            Configure(UiSetKeyBit, BtnLeft);
            Configure(UiSetKeyBit, BtnRight);
            Configure(UiSetRelBit, RelX);
            Configure(UiSetRelBit, RelY);

            Span<byte> setup = stackalloc byte[92];
            setup.Clear();
            BinaryPrimitives.WriteUInt16LittleEndian(setup, 0x06); // BUS_VIRTUAL
            "VirtualMouse"u8.CopyTo(setup[8..]);
            fixed (byte* data = setup)
                Configure(UiDevSetup, (nuint)data);
            Configure(UiDevCreate, 0);
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    public void Apply(MouseMessage message)
    {
        Span<InputEvent> events = stackalloc InputEvent[8];
        int count = Encode(message, events);
        try
        {
            WriteEvents(events[..count]);
        }
        catch (IOException original)
        {
            if (message.Type is "click" or Protocol.LeftDown or Protocol.LeftUp)
            {
                events[0] = new(EvKey, BtnLeft, 0);
                events[1] = new(EvKey, BtnRight, 0);
                events[2] = default;
                try { WriteEvents(events[..3]); }
                catch (IOException releaseError)
                {
                    throw new IOException($"{original.Message} Button release also failed: {releaseError.Message}", original);
                }
            }
            throw;
        }
    }

    internal static int Encode(MouseMessage message, Span<InputEvent> events)
    {
        switch (message.Type)
        {
            case "move" when message.Dx is int dx && message.Dy is int dy:
                events[0] = new(EvRel, RelX, dx);
                events[1] = new(EvRel, RelY, dy);
                events[2] = default;
                return 3;
            case Protocol.LeftDown:
            case Protocol.LeftUp:
                events[0] = new(EvKey, BtnLeft, message.Type == Protocol.LeftDown ? 1 : 0);
                events[1] = default;
                return 2;
            case "click" when message.Button is "left" or "right" or "double":
                ushort button = message.Button == "right" ? BtnRight : BtnLeft;
                events[0] = new(EvKey, button, 1);
                events[1] = default;
                events[2] = new(EvKey, button, 0);
                events[3] = default;
                if (message.Button != "double")
                    return 4;
                events[..4].CopyTo(events[4..]);
                return 8;
            default:
                throw new InvalidDataException("Invalid mouse input.");
        }
    }

    private unsafe void WriteEvents(ReadOnlySpan<InputEvent> events)
    {
        var bytes = MemoryMarshal.AsBytes(events);
        fixed (byte* data = bytes)
        {
            int offset = 0;
            while (offset < bytes.Length)
            {
                nint written = Write(device, data + offset, (nuint)(bytes.Length - offset));
                if (written < 0 && Marshal.GetLastPInvokeError() == Interrupted)
                    continue;
                if (written < 0)
                    throw DeviceError("write");
                if (written == 0 || written % Marshal.SizeOf<InputEvent>() != 0)
                    throw new IOException($"{DevicePath} returned an incomplete input event.");
                offset += (int)written;
            }
        }
    }

    private void Configure(uint request, nuint value)
    {
        while (Ioctl(device, request, value) < 0)
        {
            if (Marshal.GetLastPInvokeError() != Interrupted)
                throw DeviceError($"ioctl 0x{request:x}");
        }
    }

    private static IOException DeviceError(string operation)
    {
        int error = Marshal.GetLastPInvokeError();
        return new IOException($"{DevicePath} {operation} failed (errno {error}: {new Win32Exception(error).Message}).");
    }

    public void Dispose() => device.Dispose(); // Closing the descriptor removes the virtual device.

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct InputEvent(ushort type, ushort code, int value)
    {
        private readonly nint seconds = 0;
        private readonly nint microseconds = 0;
        public readonly ushort Type = type;
        public readonly ushort Code = code;
        public readonly int Value = value;
    }

    [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    private static extern int Ioctl(SafeFileHandle fd, nuint request, nuint value);

    [DllImport("libc", EntryPoint = "write", SetLastError = true)]
    private static extern unsafe nint Write(SafeFileHandle fd, byte* buffer, nuint count);
}
