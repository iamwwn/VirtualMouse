using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using VirtualMouse.Core;

namespace VirtualMouse.Server;

internal sealed class RfcommListener : IDisposable
{
    private const AddressFamily BluetoothFamily = (AddressFamily)32;
    private const int Rfcomm = 3;
    private const uint BluetoothNamespace = 16;
    private const SocketOptionName Authenticate = unchecked((SocketOptionName)0x80000001);
    private const SocketOptionName Encrypt = (SocketOptionName)2;
    private const int Register = 0;
    private const int Delete = 2;
    private readonly Socket socket;
    private readonly SocketAddress boundAddress;
    private readonly Action<string> log;

    public RfcommListener(Action<string> log)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("RFCOMM is supported on Windows only.");

        this.log = log;
        socket = new Socket(BluetoothFamily, SocketType.Stream, (ProtocolType)Rfcomm);
        bool advertised = false;
        try
        {
            socket.SetSocketOption((SocketOptionLevel)Rfcomm, Authenticate, 1);
            socket.SetSocketOption((SocketOptionLevel)Rfcomm, Encrypt, 1);
            var address = new SocketAddress(BluetoothFamily, 30);
            // SOCKADDR_BTH is packed; the last four bytes hold the RFCOMM channel.
            BinaryPrimitives.WriteUInt32LittleEndian(address.Buffer.Span[26..], uint.MaxValue);
            socket.Bind(new BluetoothEndPoint(address));
            boundAddress = ((BluetoothEndPoint)socket.LocalEndPoint!).Serialize();
            socket.Listen(8);
            SetAdvertisement(Register);
            advertised = true;
        }
        finally
        {
            if (!advertised)
                socket.Dispose();
        }
    }

    public ValueTask<Socket> AcceptAsync(CancellationToken cancellationToken) =>
        new(Task.Run(() =>
        {
            while (!socket.Poll(200_000, SelectMode.SelectRead))
                cancellationToken.ThrowIfCancellationRequested();
            cancellationToken.ThrowIfCancellationRequested();
            return socket.Accept();
        }, cancellationToken));

    public void Dispose()
    {
        try
        {
            SetAdvertisement(Delete);
        }
        catch (SocketException ex)
        {
            log($"Bluetooth SDP cleanup failed: {ex.Message} ({ex.SocketErrorCode})");
        }
        finally
        {
            socket.Dispose();
        }
    }

    private unsafe void SetAdvertisement(int operation)
    {
        Guid serviceId = Guid.Parse(Protocol.BluetoothServiceId);
        fixed (byte* address = boundAddress.Buffer.Span)
        fixed (char* name = "Virtual Mouse")
        {
            var serviceAddress = new CsAddrInfo
            {
                LocalAddress = new SocketAddressInfo { Address = (nint)address, Length = boundAddress.Size },
                SocketType = (int)SocketType.Stream,
                Protocol = Rfcomm
            };
            var query = new WsaQuerySet
            {
                Size = (uint)sizeof(WsaQuerySet),
                Name = (nint)name,
                ServiceClassId = (nint)(&serviceId),
                Namespace = BluetoothNamespace,
                AddressCount = 1,
                Addresses = (nint)(&serviceAddress)
            };
            if (WSASetServiceW(ref query, operation, 0) != 0)
                throw new SocketException(WSAGetLastError());
        }
    }

    private sealed class BluetoothEndPoint(SocketAddress address) : EndPoint
    {
        public override AddressFamily AddressFamily => BluetoothFamily;
        public override SocketAddress Serialize() => address;
        public override EndPoint Create(SocketAddress socketAddress) => new BluetoothEndPoint(socketAddress);
        public override string ToString() =>
            BinaryPrimitives.ReadUInt64LittleEndian(address.Buffer.Span[2..]).ToString("X12");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SocketAddressInfo
    {
        public nint Address;
        public int Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CsAddrInfo
    {
        public SocketAddressInfo LocalAddress;
        public SocketAddressInfo RemoteAddress;
        public int SocketType;
        public int Protocol;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WsaQuerySet
    {
        public uint Size;
        public nint Name;
        public nint ServiceClassId;
        public nint Version;
        public nint Comment;
        public uint Namespace;
        public nint ProviderId;
        public nint Context;
        public uint ProtocolCount;
        public nint Protocols;
        public nint QueryString;
        public uint AddressCount;
        public nint Addresses;
        public uint Flags;
        public nint Blob;
    }

    [DllImport("ws2_32.dll", ExactSpelling = true)]
    private static extern int WSASetServiceW(ref WsaQuerySet query, int operation, uint flags);

    [DllImport("ws2_32.dll", ExactSpelling = true)]
    private static extern int WSAGetLastError();
}
