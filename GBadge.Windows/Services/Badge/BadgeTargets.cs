using System.Runtime.InteropServices.WindowsRuntime;
using HidSharp;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace GBadge.Windows.Services.Badge;

public enum BadgeLink { Usb, Serial, Bluetooth }

/// <summary>A send that did not reach the badge, with a message meant for the user.</summary>
public sealed class BadgeException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>A badge the app can write to.</summary>
public interface IBadgeTarget
{
    BadgeLink Link { get; }

    /// <summary>Stable across rescans, so the selection survives a refresh.</summary>
    string Id { get; }

    string Name { get; }

    string Detail { get; }

    /// <summary>
    /// Set when Windows sees the badge but cannot talk to it (a driver that
    /// refuses the chip); the text says what to do about it.
    /// </summary>
    string? Problem => null;

    /// <summary>Which wire format the badge speaks; it decides capacity and the effects it has.</summary>
    BadgeFormat Format { get; }

    Task SendAsync(IReadOnlyList<SlotPayload> slots, int brightness, IProgress<double>? progress, CancellationToken cancel);
}


/// <summary>
/// The USB version: a plain HID device, VID 0416 PID 5020 ("LS32 Custm HID"),
/// written in 64-byte output reports with report ID 0.
/// </summary>
public sealed class UsbBadgeTarget(HidDevice device) : IBadgeTarget
{
    public const int VendorId = 0x0416;
    public const int ProductId = 0x5020;

    public BadgeLink Link => BadgeLink.Usb;

    public string Id => device.DevicePath;

    public string Name { get; } = ProductName(device);

    public string Detail => "USB · VID 0416 · PID 5020";

    public BadgeFormat Format => BadgeFormat.Wang;

    public bool SlowTransfer { get; init; }

    private static string ProductName(HidDevice device)
    {
        try
        {
            var name = device.GetProductName()?.Trim();
            if (!string.IsNullOrEmpty(name)) return name;
        }
        catch
        {
        }
        return Loc.Get("BadgeNameFallback");
    }

    public Task SendAsync(IReadOnlyList<SlotPayload> slots, int brightness, IProgress<double>? progress, CancellationToken cancel) => Task.Run(() =>
    {
        var payload = BadgeProtocol.Build(slots, brightness, DateTime.Now);
        HidStream stream;
        try
        {
            if (!device.TryOpen(out stream))
                throw new BadgeException(Loc.Get("ErrorUsbOpen"));
        }
        catch (BadgeException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new BadgeException(Loc.Get("ErrorUsbOpen"), ex);
        }

        using (stream)
        {
            stream.WriteTimeout = 3000;

            // Windows always counts the report ID in the length; 65 for this badge.
            int reportLength = 0;
            try { reportLength = device.GetMaxOutputReportLength(); } catch { }
            if (reportLength < BadgeProtocol.ReportSize + 1) reportLength = BadgeProtocol.ReportSize + 1;

            var report = new byte[reportLength];
            int reports = payload.Length / BadgeProtocol.ReportSize;
            for (int i = 0; i < reports; i++)
            {
                cancel.ThrowIfCancellationRequested();
                Array.Clear(report);
                Buffer.BlockCopy(payload, i * BadgeProtocol.ReportSize, report, 1, BadgeProtocol.ReportSize);
                try
                {
                    stream.Write(report);
                }
                catch (Exception ex)
                {
                    throw new BadgeException(Loc.Get("ErrorUsbWrite"), ex);
                }
                progress?.Report((i + 1) / (double)reports);

                // The original tool waits 100 ms per report; most badges keep up without it.
                if (SlowTransfer) Thread.Sleep(100);
            }
        }
    }, cancel);
}

/// <summary>
/// The Bluetooth LE version, advertised as "LSLED": the same payload,
/// written 16 bytes at a time to characteristic FEE1 of service FEE0.
/// </summary>
public sealed class BluetoothBadgeTarget(ulong address, string name) : IBadgeTarget
{
    public static readonly Guid ServiceUuid = new("0000fee0-0000-1000-8000-00805f9b34fb");
    public static readonly Guid CharacteristicUuid = new("0000fee1-0000-1000-8000-00805f9b34fb");
    private const int ChunkSize = 16;

    public BadgeLink Link => BadgeLink.Bluetooth;

    public ulong Address => address;

    public string Id => $"ble:{address:X12}";

    public string Name => string.IsNullOrWhiteSpace(name) ? "LSLED" : name;

    public string Detail => $"Bluetooth · {FormatAddress(address)}";

    public BadgeFormat Format => BadgeFormat.Wang;

    public static string FormatAddress(ulong a) =>
        string.Join(':', Enumerable.Range(0, 6).Select(i => ((a >> (8 * (5 - i))) & 0xFF).ToString("X2")));

    public async Task SendAsync(IReadOnlyList<SlotPayload> slots, int brightness, IProgress<double>? progress, CancellationToken cancel)
    {
        var payload = BadgeProtocol.Build(slots, brightness, DateTime.Now);
        using var device = await BluetoothLEDevice.FromBluetoothAddressAsync(address).AsTask(cancel)
            ?? throw new BadgeException(Loc.Get("ErrorBleNotFound"));

        var services = await device.GetGattServicesForUuidAsync(ServiceUuid, BluetoothCacheMode.Uncached).AsTask(cancel);
        if (services.Status != GattCommunicationStatus.Success || services.Services.Count == 0)
            throw new BadgeException(Loc.Get("ErrorBleService"));

        try
        {
            var service = services.Services[0];
            var characteristics = await service.GetCharacteristicsForUuidAsync(CharacteristicUuid, BluetoothCacheMode.Uncached).AsTask(cancel);
            if (characteristics.Status != GattCommunicationStatus.Success || characteristics.Characteristics.Count == 0)
                throw new BadgeException(Loc.Get("ErrorBleService"));

            var characteristic = characteristics.Characteristics[0];
            bool withResponse = characteristic.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Write);
            var option = withResponse ? GattWriteOption.WriteWithResponse : GattWriteOption.WriteWithoutResponse;

            int chunks = (payload.Length + ChunkSize - 1) / ChunkSize;
            for (int i = 0; i < chunks; i++)
            {
                cancel.ThrowIfCancellationRequested();
                int length = Math.Min(ChunkSize, payload.Length - i * ChunkSize);
                var buffer = payload.AsBuffer(i * ChunkSize, length);
                var result = await characteristic.WriteValueWithResultAsync(buffer, option).AsTask(cancel);
                if (result.Status != GattCommunicationStatus.Success)
                    throw new BadgeException(Loc.Get("ErrorBleWrite"));
                progress?.Report((i + 1) / (double)chunks);

                // Without acknowledgements nothing paces the writes, so the badge gets a moment.
                if (!withResponse) await Task.Delay(20, cancel);
            }
        }
        finally
        {
            foreach (var s in services.Services) s.Dispose();
        }
    }
}

/// <summary>
/// The older badges whose USB chip is a Prolific PL2303 serial bridge
/// (VID 067B, PID 2303). Windows shows them as a COM port; the payload and
/// its pacing are in <see cref="SerialBadgeProtocol"/>.
/// </summary>
public sealed class SerialBadgeTarget(SerialDevice device) : IBadgeTarget
{
    public const int VendorId = 0x067B;
    public const int ProductId = 0x2303;

    private readonly string _port = PortOf(device);
    private readonly string _friendly = FriendlyOf(device);

    public BadgeLink Link => BadgeLink.Serial;

    public string Id => device.DevicePath;

    public string Name => Loc.GetFormat("SerialBadgeName", _port);

    public string Detail => $"USB · PL2303 · {_port}";

    public BadgeFormat Format => Pl2303Badge.FormatFor(Id, SettingsService.Instance.Settings.SerialProtocol);

    /// <summary>
    /// Prolific's current driver deliberately refuses the PL2303HXA and other
    /// old or cloned chips: the port is listed, renamed "PHASED OUT SINCE 2012",
    /// and every open fails. That is the chip in most of these badges.
    /// </summary>
    public bool DriverBlocked => _friendly.Contains("PHASED OUT", StringComparison.OrdinalIgnoreCase)
        || _friendly.Contains("CONTACT YOUR SUPPLIER", StringComparison.OrdinalIgnoreCase);

    public string? Problem => DriverBlocked ? Loc.Get("ProblemPl2303Driver") : null;

    private static string PortOf(SerialDevice d)
    {
        try { return d.GetFileSystemName(); }
        catch { return Path.GetFileName(d.DevicePath); }
    }

    private static string FriendlyOf(SerialDevice d)
    {
        try { return d.GetFriendlyName() ?? ""; }
        catch { return ""; }
    }

    public Task SendAsync(IReadOnlyList<SlotPayload> slots, int brightness, IProgress<double>? progress, CancellationToken cancel) => Task.Run(() =>
    {
        // Brightness is not part of either PL2303 protocol; the badge's own button sets it.
        SerialStream stream;
        try
        {
            stream = device.Open();
            stream.DataBits = 8;
            stream.Parity = SerialParity.None;
            stream.StopBits = 1;
            stream.WriteTimeout = 5000;
        }
        catch (Exception ex)
        {
            AppLog.Write($"Serial open {_port} failed: {ex.Message}");
            throw new BadgeException(Loc.Get(DriverBlocked ? "ProblemPl2303Driver" : "ErrorSerialOpen"), ex);
        }

        using (stream)
        {
            try
            {
                var used = Pl2303Badge.Send(Id, new ComLine(stream), SettingsService.Instance.Settings.SerialProtocol, slots, progress, cancel);
                AppLog.Write($"Sent to {_port} as {used}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not BadgeException)
            {
                throw new BadgeException(Loc.Get("ErrorUsbWrite"), ex);
            }
        }
    }, cancel);

    /// <summary>A COM port as an <see cref="ISerialLine"/>.</summary>
    private sealed class ComLine(SerialStream stream) : ISerialLine
    {
        public void SetBaudRate(int baudRate) => stream.BaudRate = baudRate;

        public void Write(byte[] data)
        {
            stream.Write(data, 0, data.Length);
            stream.Flush();
        }

        public byte[] Read(int timeoutMs)
        {
            var buffer = new byte[256];
            try
            {
                stream.ReadTimeout = Math.Max(1, timeoutMs);
                int read = stream.Read(buffer, 0, buffer.Length);
                return buffer[..Math.Max(0, read)];
            }
            catch (TimeoutException)
            {
                return [];
            }
            catch (IOException)
            {
                return [];
            }
        }
    }
}

/// <summary>
/// The same PL2303 serial badges, with Windows' own WinUSB driver bound to the
/// chip instead of Prolific's: GBadge drives the chip itself
/// (<see cref="Pl2303WinUsb"/>), so the driver that refuses old chips is out of
/// the picture. This is how the owner's badge is tested.
/// </summary>
public sealed class WinUsbSerialBadgeTarget(Pl2303Device device) : IBadgeTarget
{
    public BadgeLink Link => BadgeLink.Serial;

    public string Id => device.DevicePath;

    public string InstanceId => device.InstanceId;

    public string Name => Loc.GetFormat("SerialBadgeName", "WinUSB");

    public string Detail => "USB · PL2303 · WinUSB";

    public BadgeFormat Format => Pl2303Badge.FormatFor(Id, SettingsService.Instance.Settings.SerialProtocol);

    public Task SendAsync(IReadOnlyList<SlotPayload> slots, int brightness, IProgress<double>? progress, CancellationToken cancel) => Task.Run(() =>
    {
        Pl2303Port port;
        try
        {
            port = Pl2303WinUsb.Open(device, MiniLedProtocol.BaudRate);
        }
        catch (Exception ex)
        {
            AppLog.Write($"WinUSB open failed: {ex}");
            throw new BadgeException(Loc.GetFormat("ErrorWinUsbOpen", ex.Message), ex);
        }

        using (port)
        {
            try
            {
                var used = Pl2303Badge.Send(Id, port, SettingsService.Instance.Settings.SerialProtocol, slots, progress, cancel);
                AppLog.Write($"Sent over WinUSB as {used}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not BadgeException)
            {
                throw new BadgeException(Loc.Get("ErrorUsbWrite"), ex);
            }
        }
    }, cancel);
}
