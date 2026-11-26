using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GBadge.Windows.Services.Badge;

/// <summary>A PL2303 chip that Windows has bound to its own WinUSB driver.</summary>
public sealed record Pl2303Device(string DevicePath, string InstanceId);

/// <summary>
/// Talks to a Prolific PL2303 USB-serial chip directly through WinUSB, the
/// generic driver built into Windows, so no Prolific driver is needed (and the
/// one Windows installs, which refuses old PL2303HXA chips, is out of the way).
/// It does what the Linux pl2303 driver does: the vendor start-up sequence,
/// SET_LINE_CODING for the baud rate, DTR and RTS on, then bulk writes.
/// </summary>
public static class Pl2303WinUsb
{
    public const int VendorId = 0x067B;
    public const int ProductId = 0x2303;

    /// <summary>GUID_DEVINTERFACE_USB_DEVICE: every USB device exposes it, whatever its driver.</summary>
    private static readonly Guid UsbDeviceInterface = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");

    /// <summary>Present PL2303 chips whose function driver is WinUSB.</summary>
    public static List<Pl2303Device> FindDevices()
    {
        var found = new List<Pl2303Device>();
        var guid = UsbDeviceInterface;
        IntPtr set = SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (set == new IntPtr(-1)) return found;
        try
        {
            var iface = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref iface); i++)
            {
                var info = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                var path = InterfacePath(set, ref iface, ref info);
                if (path is null || !path.Contains("vid_067b&pid_2303", StringComparison.OrdinalIgnoreCase)) continue;

                var service = RegistryString(set, ref info, SPDRP_SERVICE);
                if (!string.Equals(service, "WinUSB", StringComparison.OrdinalIgnoreCase)) continue;

                found.Add(new Pl2303Device(path, InstanceId(set, ref info) ?? path));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return found;
    }

    public static Pl2303Port Open(Pl2303Device device, int baudRate) => new(device.DevicePath, baudRate);

    // ------------------------------------------------------------ SetupAPI helpers

    private static string? InterfacePath(IntPtr set, ref SP_DEVICE_INTERFACE_DATA iface, ref SP_DEVINFO_DATA info)
    {
        SetupDiGetDeviceInterfaceDetail(set, ref iface, IntPtr.Zero, 0, out int size, IntPtr.Zero);
        if (size <= 0) return null;
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            // cbSize is the fixed part of SP_DEVICE_INTERFACE_DETAIL_DATA_W: 8 on 64-bit.
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
            if (!SetupDiGetDeviceInterfaceDetail(set, ref iface, buffer, size, out _, ref info)) return null;
            return Marshal.PtrToStringUni(buffer + 4);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static string? RegistryString(IntPtr set, ref SP_DEVINFO_DATA info, int property)
    {
        var buffer = new byte[512];
        if (!SetupDiGetDeviceRegistryProperty(set, ref info, property, out _, buffer, buffer.Length, out int size)) return null;
        return System.Text.Encoding.Unicode.GetString(buffer, 0, Math.Max(0, size)).TrimEnd('\0');
    }

    private static string? InstanceId(IntPtr set, ref SP_DEVINFO_DATA info)
    {
        var text = new char[512];
        return SetupDiGetDeviceInstanceId(set, ref info, text, text.Length, out int size)
            ? new string(text, 0, Math.Max(0, size - 1))
            : null;
    }

    // ------------------------------------------------------------ interop

    private const int DIGCF_PRESENT = 0x02;
    private const int DIGCF_DEVICEINTERFACE = 0x10;
    private const int SPDRP_SERVICE = 0x04;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public int cbSize;
        public Guid ClassGuid;
        public int DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string? enumerator, IntPtr parent, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, int index, ref SP_DEVICE_INTERFACE_DATA data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA iface, IntPtr detail, int size, out int required, IntPtr info);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA iface, IntPtr detail, int size, out int required, ref SP_DEVINFO_DATA info);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceRegistryProperty(IntPtr set, ref SP_DEVINFO_DATA info, int property, out int type, byte[] buffer, int size, out int required);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref SP_DEVINFO_DATA info, char[] id, int size, out int required);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
}

/// <summary>An open PL2303 over WinUSB, configured 8N1 at a fixed baud rate.</summary>
public sealed class Pl2303Port : IDisposable, ISerialLine
{
    private readonly SafeFileHandle _file;
    private IntPtr _usb;
    private readonly byte _bulkOut;
    private readonly byte _bulkIn;

    internal Pl2303Port(string path, int baudRate)
    {
        // WinUSB requires an overlapped handle even for synchronous calls.
        _file = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero,
            OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (_file.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not open the PL2303 device");

        if (!WinUsb_Initialize(_file, out _usb))
        {
            int error = Marshal.GetLastWin32Error();
            _file.Dispose();
            throw new Win32Exception(error, "WinUSB would not take the PL2303 device");
        }

        try
        {
            (_bulkOut, _bulkIn) = FindBulkPipes();
            uint timeout = 5000;
            WinUsb_SetPipePolicy(_usb, _bulkOut, PIPE_TRANSFER_TIMEOUT, sizeof(uint), ref timeout);
            Initialise(baudRate);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    void ISerialLine.Write(byte[] data) => Write(data);

    /// <summary>Raw bytes out of the serial line.</summary>
    public void Write(ReadOnlySpan<byte> data)
    {
        var buffer = data.ToArray();
        int offset = 0;
        while (offset < buffer.Length)
        {
            int chunk = Math.Min(4096, buffer.Length - offset);
            var part = offset == 0 && chunk == buffer.Length ? buffer : buffer[offset..(offset + chunk)];
            if (!WinUsb_WritePipe(_usb, _bulkOut, part, part.Length, out int written, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Writing to the PL2303 failed");
            if (written <= 0) throw new IOException("The PL2303 accepted no data");
            offset += written;
        }
    }

    private (byte Out, byte In) FindBulkPipes()
    {
        if (!WinUsb_QueryInterfaceSettings(_usb, 0, out var descriptor))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read the PL2303 interface");
        byte output = 0, input = 0;
        for (byte i = 0; i < descriptor.bNumEndpoints; i++)
        {
            if (!WinUsb_QueryPipe(_usb, 0, i, out var pipe) || pipe.PipeType != UsbdPipeTypeBulk) continue;
            if ((pipe.PipeId & 0x80) == 0) output = pipe.PipeId;
            else input = pipe.PipeId;
        }
        if (output == 0) throw new IOException("The PL2303 has no bulk OUT endpoint");
        return (output, input);
    }

    /// <summary>Changes the line rate on an open port (8N1 stays).</summary>
    public void SetBaudRate(int baudRate) => SetLine(baudRate);

    /// <summary>Whatever the badge sent back within <paramref name="timeoutMs"/>; empty when it sent nothing.</summary>
    public byte[] Read(int timeoutMs)
    {
        if (_bulkIn == 0) return [];
        uint timeout = (uint)Math.Max(1, timeoutMs);
        WinUsb_SetPipePolicy(_usb, _bulkIn, PIPE_TRANSFER_TIMEOUT, sizeof(uint), ref timeout);
        var buffer = new byte[256];
        return WinUsb_ReadPipe(_usb, _bulkIn, buffer, buffer.Length, out int read, IntPtr.Zero) && read > 0
            ? buffer[..read]
            : [];
    }

    /// <summary>
    /// The start-up sequence of Linux's pl2303 driver for HX-type chips
    /// (pl2303_startup and pl2303_open), then 8N1 at the requested rate with
    /// DTR and RTS raised, as a serial port opened by pyserial would have them.
    /// </summary>
    private void Initialise(int baudRate)
    {
        VendorRead(0x8484);
        VendorWrite(0x0404, 0);
        VendorRead(0x8484);
        VendorRead(0x8383);
        VendorRead(0x8484);
        VendorWrite(0x0404, 1);
        VendorRead(0x8484);
        VendorRead(0x8383);
        VendorWrite(0, 1);
        VendorWrite(1, 0);
        VendorWrite(2, 0x44);

        // Reset the upstream and downstream data pipes.
        VendorWrite(8, 0);
        VendorWrite(9, 0);

        SetLine(baudRate);

        // SET_CONTROL_LINE_STATE: DTR | RTS.
        Control(0x21, 0x22, 0x03, 0, []);
    }

    /// <summary>
    /// SET_LINE_CODING (rate little-endian, 1 stop bit, no parity, 8 data bits),
    /// then hardware flow control off. The start-up sequence leaves register 0
    /// at 1, which Linux's set_termios clears again; left set, the chip can hold
    /// data back waiting for a CTS the badge never raises.
    /// </summary>
    private void SetLine(int baudRate)
    {
        var coding = new byte[7];
        BitConverter.TryWriteBytes(coding.AsSpan(0, 4), (uint)baudRate);
        coding[4] = 0;
        coding[5] = 0;
        coding[6] = 8;
        Control(0x21, 0x20, 0, 0, coding);
        VendorWrite(0, 0);
    }

    private void VendorRead(ushort value)
    {
        var buffer = new byte[1];
        // Some clones stall these reads; the Linux driver ignores their result too.
        TryControl(0xC0, 0x01, value, 0, buffer);
    }

    private void VendorWrite(ushort value, ushort index) => Control(0x40, 0x01, value, index, []);

    private void Control(byte type, byte request, ushort value, ushort index, byte[] data)
    {
        if (!TryControl(type, request, value, index, data))
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"PL2303 control request 0x{request:X2} failed");
    }

    private bool TryControl(byte type, byte request, ushort value, ushort index, byte[] data)
    {
        var setup = new WINUSB_SETUP_PACKET
        {
            RequestType = type,
            Request = request,
            Value = value,
            Index = index,
            Length = (ushort)data.Length,
        };
        return WinUsb_ControlTransfer(_usb, setup, data, data.Length, out _, IntPtr.Zero);
    }

    public void Dispose()
    {
        if (_usb != IntPtr.Zero)
        {
            WinUsb_Free(_usb);
            _usb = IntPtr.Zero;
        }
        _file.Dispose();
    }

    // ------------------------------------------------------------ interop

    private const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80, FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint PIPE_TRANSFER_TIMEOUT = 0x03;
    private const int UsbdPipeTypeBulk = 2;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WINUSB_SETUP_PACKET
    {
        public byte RequestType;
        public byte Request;
        public ushort Value;
        public ushort Index;
        public ushort Length;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct USB_INTERFACE_DESCRIPTOR
    {
        public byte bLength, bDescriptorType, bInterfaceNumber, bAlternateSetting, bNumEndpoints,
            bInterfaceClass, bInterfaceSubClass, bInterfaceProtocol, iInterface;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINUSB_PIPE_INFORMATION
    {
        public int PipeType;
        public byte PipeId;
        public ushort MaximumPacketSize;
        public byte Interval;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_Initialize(SafeFileHandle device, out IntPtr handle);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_Free(IntPtr handle);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_QueryInterfaceSettings(IntPtr handle, byte alternate, out USB_INTERFACE_DESCRIPTOR descriptor);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_QueryPipe(IntPtr handle, byte alternate, byte index, out WINUSB_PIPE_INFORMATION pipe);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_SetPipePolicy(IntPtr handle, byte pipe, uint policy, uint length, ref uint value);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_ControlTransfer(IntPtr handle, WINUSB_SETUP_PACKET setup, byte[] buffer, int length, out int transferred, IntPtr overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_ReadPipe(IntPtr handle, byte pipe, byte[] buffer, int length, out int read, IntPtr overlapped);

    [DllImport("winusb.dll", SetLastError = true)]
    private static extern bool WinUsb_WritePipe(IntPtr handle, byte pipe, byte[] buffer, int length, out int written, IntPtr overlapped);
}
