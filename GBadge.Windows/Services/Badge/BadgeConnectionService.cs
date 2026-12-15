using HidSharp;
using Windows.Devices.Bluetooth.Advertisement;

namespace GBadge.Windows.Services.Badge;

/// <summary>
/// Finds badges and sends to them. USB badges, both the HID kind and the
/// older PL2303 serial kind, are watched all the time (an arrival costs nothing
/// to notice); Bluetooth is scanned only when asked,
/// plus briefly at start, because a running scan keeps the radio busy.
/// Events are raised on the UI thread.
/// </summary>
public sealed class BadgeConnectionService
{
    public static BadgeConnectionService Instance { get; } = new();

    private readonly object _gate = new();
    private readonly Dictionary<string, IBadgeTarget> _bluetooth = [];
    private List<IBadgeTarget> _usb = [];
    private BluetoothLEAdvertisementWatcher? _watcher;
    private CancellationTokenSource? _scanStop;
    private Timer? _usbDebounce;
    private global::Windows.Devices.Enumeration.DeviceWatcher? _usbWatcher;
    private string? _selectedId;
    private bool _started;

    public event Action? TargetsChanged;
    public event Action? ScanStateChanged;

    public bool IsScanning { get; private set; }

    public bool IsSending { get; private set; }

    /// <summary>False once Windows said there is no usable Bluetooth radio.</summary>
    public bool BluetoothAvailable { get; private set; } = true;

    public IReadOnlyList<IBadgeTarget> Targets
    {
        get
        {
            lock (_gate)
                return [.. _usb, .. _bluetooth.Values.OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)];
        }
    }

    /// <summary>The badge a send goes to: the user's pick, else USB first, else the last Bluetooth one.</summary>
    public IBadgeTarget? Selected
    {
        get
        {
            var all = Targets;
            return all.FirstOrDefault(t => t.Id == _selectedId) ?? all.FirstOrDefault();
        }
        set
        {
            _selectedId = value?.Id;
            Raise(TargetsChanged);
        }
    }

    public void Start()
    {
        if (_started) return;
        _started = true;

        var settings = SettingsService.Instance.Settings;
        if (settings.LastBluetoothAddress is ulong known)
        {
            lock (_gate)
            {
                var remembered = new BluetoothBadgeTarget(known, settings.LastBluetoothName ?? "LSLED");
                _bluetooth[remembered.Id] = remembered;
            }
        }

        RefreshUsb();
        DeviceList.Local.Changed += (_, _) => QueueUsbRefresh();

        // HidSharp only reports HID and serial devices; a PL2303 on WinUSB is
        // neither, so USB device arrivals are watched as well.
        try
        {
            _usbWatcher = global::Windows.Devices.Enumeration.DeviceInformation.CreateWatcher(
                "System.Devices.InterfaceClassGuid:=\"{A5DCBF10-6530-11D2-901F-00C04FB951ED}\" AND System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True");
            bool ready = false;
            _usbWatcher.Added += (_, _) => { if (ready) QueueUsbRefresh(); };
            _usbWatcher.Removed += (_, _) => QueueUsbRefresh();
            _usbWatcher.Updated += (_, _) => { if (ready) QueueUsbRefresh(); };
            _usbWatcher.EnumerationCompleted += (_, _) => ready = true;
            _usbWatcher.Start();
        }
        catch (Exception ex)
        {
            AppLog.Write($"USB watcher unavailable: {ex.Message}");
        }

        StartBluetoothScan(TimeSpan.FromSeconds(15));
    }

    /// <param name="force">Rebuild the targets even if the same devices are present, to pick up a settings change.</param>
    public void RefreshUsb(bool force = false)
    {
        List<IBadgeTarget> found;
        try
        {
            var slow = SettingsService.Instance.Settings.SlowTransfer;
            found = DeviceList.Local.GetHidDevices(UsbBadgeTarget.VendorId, UsbBadgeTarget.ProductId)
                .Where(d =>
                {
                    try { return d.GetMaxOutputReportLength() >= BadgeProtocol.ReportSize; }
                    catch { return false; }
                })
                .GroupBy(d => d.DevicePath, StringComparer.OrdinalIgnoreCase)
                .Select(g => (IBadgeTarget)new UsbBadgeTarget(g.First()) { SlowTransfer = slow })
                .ToList();

            // Serial badges: the PL2303 bridge. Other COM ports (Bluetooth links,
            // controllers) are left out by their vendor and product IDs.
            foreach (var serial in DeviceList.Local.GetSerialDevices())
            {
                bool isBadge;
                try { isBadge = serial.VendorID == SerialBadgeTarget.VendorId && serial.ProductID == SerialBadgeTarget.ProductId; }
                catch { isBadge = false; }
                if (isBadge) found.Add(new SerialBadgeTarget(serial));
            }

            // The same chip with Windows' WinUSB driver bound to it: no COM port, GBadge drives it.
            found.AddRange(Pl2303WinUsb.FindDevices().Select(d => (IBadgeTarget)new WinUsbSerialBadgeTarget(d)));
        }
        catch (Exception ex)
        {
            AppLog.Write($"USB scan failed: {ex.Message}");
            found = [];
        }

        bool changed;
        lock (_gate)
        {
            changed = !found.Select(f => f.Id + f.Problem).SequenceEqual(_usb.Select(u => u.Id + u.Problem));
            _usb = found;
        }
        if (changed || force) Raise(TargetsChanged);
    }

    /// <summary>Plugging in raises a burst of changes, one per interface; they are handled once.</summary>
    private void QueueUsbRefresh()
    {
        _usbDebounce?.Dispose();
        _usbDebounce = new Timer(_ => RefreshUsb(), null, 400, Timeout.Infinite);
    }

    // ------------------------------------------------------------ Bluetooth

    public void StartBluetoothScan(TimeSpan duration)
    {
        if (IsScanning) return;
        try
        {
            _watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
            _watcher.Received += Watcher_Received;
            _watcher.Stopped += (_, args) =>
            {
                if (args.Error != global::Windows.Devices.Bluetooth.BluetoothError.Success)
                {
                    BluetoothAvailable = false;
                    AppLog.Write($"Bluetooth scan stopped: {args.Error}");
                }
                IsScanning = false;
                Raise(ScanStateChanged);
            };
            _watcher.Start();
            IsScanning = true;
            BluetoothAvailable = true;
            Raise(ScanStateChanged);

            _scanStop = new CancellationTokenSource();
            var stop = _scanStop.Token;
            _ = Task.Delay(duration, stop).ContinueWith(t =>
            {
                if (!t.IsCanceled) StopBluetoothScan();
            }, TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            BluetoothAvailable = false;
            IsScanning = false;
            AppLog.Write($"Bluetooth scan unavailable: {ex.Message}");
            Raise(ScanStateChanged);
        }
    }

    public void StopBluetoothScan()
    {
        _scanStop?.Cancel();
        var watcher = _watcher;
        _watcher = null;
        try { watcher?.Stop(); } catch { }
        IsScanning = false;
        Raise(ScanStateChanged);
    }

    private void Watcher_Received(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        var name = args.Advertisement.LocalName ?? "";
        bool isBadge = name.StartsWith("LSLED", StringComparison.OrdinalIgnoreCase)
            || args.Advertisement.ServiceUuids.Contains(BluetoothBadgeTarget.ServiceUuid);
        if (!isBadge) return;

        var target = new BluetoothBadgeTarget(args.BluetoothAddress, name);
        bool added;
        lock (_gate)
        {
            added = !_bluetooth.ContainsKey(target.Id)
                || (_bluetooth[target.Id].Name != target.Name && name.Length > 0);
            if (added) _bluetooth[target.Id] = target;
        }
        if (added) Raise(TargetsChanged);
    }

    // ------------------------------------------------------------ sending

    public async Task SendAsync(IReadOnlyList<SlotPayload> slots, int brightness, IProgress<double>? progress, CancellationToken cancel = default)
    {
        var target = Selected ?? throw new BadgeException(Loc.Get("ErrorNoBadge"));
        if (!BadgeComposer.Fits(slots, target.Format))
            throw new BadgeException(Loc.Get(BadgeComposer.TooLargeKey(target.Format)));
        if (IsSending)
            throw new BadgeException(Loc.Get("ErrorBusy"));

        IsSending = true;
        Raise(TargetsChanged);
        try
        {
            // A scan and a connection compete for the same radio.
            if (target.Link == BadgeLink.Bluetooth && IsScanning) StopBluetoothScan();
            await target.SendAsync(slots, brightness, progress, cancel);

            if (target is BluetoothBadgeTarget ble)
            {
                var settings = SettingsService.Instance.Settings;
                settings.LastBluetoothAddress = ble.Address;
                settings.LastBluetoothName = ble.Name;
                SettingsService.Instance.Save();
            }
        }
        catch (Exception ex) when (ex is not BadgeException and not OperationCanceledException)
        {
            AppLog.Write($"Send failed: {ex}");
            throw new BadgeException(Loc.GetFormat("ErrorGeneric", ex.Message), ex);
        }
        finally
        {
            IsSending = false;
            Raise(TargetsChanged);
        }
    }

    public void Forget(IBadgeTarget target)
    {
        lock (_gate) _bluetooth.Remove(target.Id);
        var settings = SettingsService.Instance.Settings;
        if (target is BluetoothBadgeTarget ble && settings.LastBluetoothAddress == ble.Address)
        {
            settings.LastBluetoothAddress = null;
            settings.LastBluetoothName = null;
            SettingsService.Instance.Save();
        }
        Raise(TargetsChanged);
    }

    public void Shutdown()
    {
        StopBluetoothScan();
        try { _usbWatcher?.Stop(); } catch { }
        _usbDebounce?.Dispose();
    }

    private static void Raise(Action? handler)
    {
        if (handler is not null) UiThread.Post(handler);
    }
}
