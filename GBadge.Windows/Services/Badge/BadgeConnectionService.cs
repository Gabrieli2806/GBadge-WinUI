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
    private readonly BluetoothBadgeList _bluetooth = new();
    private readonly BadgeSender _sender = new(key => Loc.Get(key), AppLog.Write);
    private List<IBadgeTarget> _usb = [];
    private BluetoothLEAdvertisementWatcher? _watcher;
    private CancellationTokenSource? _scanStop;
    private Timer? _usbDebounce;
    private global::Windows.Devices.Enumeration.DeviceWatcher? _usbWatcher;
    private string? _selectedId;
    private bool _started;

    private BadgeConnectionService() => _sender.ActivityChanged += () => Raise(TargetsChanged);

    /// <summary>The badges, the selected one or what the badge is being used for changed.</summary>
    public event Action? TargetsChanged;
    public event Action? ScanStateChanged;

    public bool IsScanning { get; private set; }

    public bool IsSending => _sender.Activity == BadgeActivity.Sending;

    public bool IsSwitchingDriver => _sender.Activity == BadgeActivity.SwitchingDriver;

    /// <summary>A send or a driver change is running, whoever started it: nothing else can use the badge.</summary>
    public bool IsBusy => _sender.Activity != BadgeActivity.None;

    /// <summary>What to tell the user while <see cref="IsBusy"/>.</summary>
    public string BusyText => _sender.BusyText;

    /// <summary>False once Windows said there is no usable Bluetooth radio.</summary>
    public bool BluetoothAvailable { get; private set; } = true;

    public IReadOnlyList<IBadgeTarget> Targets
    {
        get
        {
            lock (_gate)
                return [.. _usb, .. _bluetooth.Items
                    .Select(b => new BluetoothBadgeTarget(b.Address, b.Name, b.Seen))
                    .OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)];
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
            lock (_gate) _bluetooth.Remember(known, settings.LastBluetoothName ?? "LSLED");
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

        bool changed;
        lock (_gate) changed = _bluetooth.See(args.BluetoothAddress, name);
        if (changed) Raise(TargetsChanged);
    }

    // ------------------------------------------------------------ sending

    public async Task SendAsync(IReadOnlyList<SlotPayload> slots, int brightness, IProgress<double>? progress, CancellationToken cancel = default)
    {
        var target = Selected;
        // A scan and a connection compete for the same radio.
        if (target?.Link == BadgeLink.Bluetooth && !IsBusy && IsScanning) StopBluetoothScan();
        await _sender.SendAsync(target, slots, brightness, progress, cancel);

        if (target is BluetoothBadgeTarget ble)
        {
            bool changed;
            lock (_gate) changed = _bluetooth.See(ble.Address, "");
            if (changed) Raise(TargetsChanged);

            var settings = SettingsService.Instance.Settings;
            settings.LastBluetoothAddress = ble.Address;
            settings.LastBluetoothName = ble.Name;
            SettingsService.Instance.Save();
        }
    }

    /// <summary>Takes the badge while its driver is changed; null when it is in use. Dispose it at the end.</summary>
    public IDisposable? TryBeginDriverSwitch() => _sender.TryBegin(BadgeActivity.SwitchingDriver);

    /// <inheritdoc cref="BadgeSender.CloseAsync"/>
    public Task CloseAsync() => _sender.CloseAsync();

    public void Forget(IBadgeTarget target)
    {
        if (target is not BluetoothBadgeTarget ble) return;
        lock (_gate) _bluetooth.Forget(ble.Address);
        var settings = SettingsService.Instance.Settings;
        if (settings.LastBluetoothAddress == ble.Address)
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
