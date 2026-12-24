using Microsoft.UI.Xaml.Automation;

namespace GBadge.Windows.Views;

public sealed partial class DevicePage : Page
{
    private bool _loading = true;
    private readonly string _brightnessDesc;

    public DevicePage()
    {
        InitializeComponent();
        _brightnessDesc = BrightnessDescText.Text;      // the localised text x:Uid put there
        _loading = false;
        Loaded += (_, _) =>
        {
            BadgeConnectionService.Instance.TargetsChanged += Render;
            BadgeConnectionService.Instance.ScanStateChanged += RenderScan;
            ProjectService.Instance.ProjectReplaced += RenderSettings;
            Render();
            RenderScan();
            RenderSettings();
        };
        Unloaded += (_, _) =>
        {
            BadgeConnectionService.Instance.TargetsChanged -= Render;
            BadgeConnectionService.Instance.ScanStateChanged -= RenderScan;
            ProjectService.Instance.ProjectReplaced -= RenderSettings;
        };
    }

    private void RenderSettings()
    {
        _loading = true;
        var brightness = ProjectService.Instance.Current.Brightness.ToString();
        BrightnessCombo.SelectedItem = BrightnessCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == brightness)
            ?? BrightnessCombo.Items[^1];
        SlowToggle.IsOn = SettingsService.Instance.Settings.SlowTransfer;
        var protocol = SettingsService.Instance.Settings.SerialProtocol.ToString();
        ProtocolCombo.SelectedItem = ProtocolCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == protocol)
            ?? ProtocolCombo.Items[0];
        _loading = false;
    }

    private void Render()
    {
        var service = BadgeConnectionService.Instance;
        var targets = service.Targets;
        var selected = service.Selected;

        _loading = true;
        TargetList.Items.Clear();
        foreach (var target in targets)
            TargetList.Items.Add(Row(target, target.Id == selected?.Id));
        TargetList.SelectedIndex = selected is null ? -1 : targets.ToList().FindIndex(t => t.Id == selected.Id);
        _loading = false;

        EmptyState.Visibility = targets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TargetList.Visibility = targets.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        bool busy = service.IsBusy;
        TestButton.IsEnabled = BlankButton.IsEnabled = !busy && selected is not null;

        var problem = targets.Select(t => t.Problem).FirstOrDefault(p => p is not null);
        DriverBar.Message = problem ?? "";
        DriverBar.IsOpen = problem is not null && !service.IsSwitchingDriver;

        // The driver card appears for PL2303 badges only, on whichever driver they are.
        bool onWinUsb = targets.Any(t => t is WinUsbSerialBadgeTarget);
        bool onProlific = targets.Any(t => t is SerialBadgeTarget);
        DriverCard.Visibility = onWinUsb || onProlific ? Visibility.Visible : Visibility.Collapsed;
        DriverCardStatus.Text = Loc.Get(onWinUsb ? "DriverOnWinUsb" : problem is not null ? "DriverOnProlificBlocked" : "DriverOnProlific");
        UseWinUsbButton.IsEnabled = onProlific && !busy;
        UseProlificButton.IsEnabled = onWinUsb && !busy;
        DriverRing.IsActive = service.IsSwitchingDriver;

        // PL2303 badges have no brightness command; their own button sets it.
        BrightnessDescText.Text = selected is not null && !BadgeCapabilities.SupportsBrightness(selected.Format)
            ? Loc.Get("BrightnessOnBadge")
            : _brightnessDesc;
        BrightnessCombo.IsEnabled = selected is null || BadgeCapabilities.SupportsBrightness(selected.Format);
    }

    private void Protocol_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ProtocolCombo.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        SettingsService.Instance.Settings.SerialProtocol = Enum.Parse<SerialProtocolChoice>(tag);
        SettingsService.Instance.Save();
        BadgeConnectionService.Instance.RefreshUsb(force: true);
    }

    private async void UseWinUsb_Click(object sender, RoutedEventArgs e) => await SwitchDriverAsync("WinUsb");

    private async void UseProlific_Click(object sender, RoutedEventArgs e) => await SwitchDriverAsync("Prolific");

    /// <summary>
    /// Runs Tools\pl2303-driver.ps1 elevated (one UAC prompt). It only touches
    /// devices with VID 067B and PID 2303, and undoes a switch that fails halfway.
    /// </summary>
    private async Task SwitchDriverAsync(string driver)
    {
        var script = Path.Combine(AppContext.BaseDirectory, "Tools", "pl2303-driver.ps1");
        // Held by the service, not by this page, which is created again on every visit.
        using var turn = BadgeConnectionService.Instance.TryBeginDriverSwitch();
        if (turn is null) return;
        ResultBar.IsOpen = false;
        var logPath = Path.Combine(Path.GetTempPath(), $"gbadge-driver-{Guid.NewGuid():N}.log");
        int code;
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\" -Driver {driver} -LogPath \"{logPath}\"")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
            };
            using var process = System.Diagnostics.Process.Start(start);
            if (process is null) throw new InvalidOperationException("Windows did not start PowerShell.");
            await process.WaitForExitAsync();
            code = process.ExitCode;
            LogDriverSwitch(driver, code, logPath);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            code = -1;      // the UAC prompt was declined
        }
        catch (Exception ex)
        {
            AppLog.Write($"Driver switch failed to start: {ex}");
            code = 1;
        }

        // Windows needs a moment to bring the device back on its new driver.
        await Task.Delay(1500);
        BadgeConnectionService.Instance.RefreshUsb(force: true);

        ResultBar.Severity = code == 0 ? InfoBarSeverity.Success : code == -1 ? InfoBarSeverity.Informational : InfoBarSeverity.Error;
        ResultBar.Title = Loc.Get(code switch
        {
            0 => driver == "WinUsb" ? "DriverSwitchedWinUsb" : "DriverSwitchedProlific",
            -1 => "DriverSwitchCancelled",
            3 => "DriverSwitchNoDevice",
            // 1: rolled back; 2: the script had no administrator rights and changed nothing.
            1 or 2 when driver == "WinUsb" => "DriverSwitchFailed",
            _ => "DriverRestoreFailed",
        });
        ResultBar.Message = "";
        ResultBar.IsOpen = true;
    }

    /// <summary>Keeps what the elevated script wrote: its window is hidden, so nobody else saw it.</summary>
    private static void LogDriverSwitch(string driver, int code, string logPath)
    {
        var said = "";
        try
        {
            if (File.Exists(logPath))
            {
                said = File.ReadAllText(logPath).Trim();
                File.Delete(logPath);
            }
        }
        catch (Exception ex)
        {
            said += $" (its log: {ex.Message})";
        }
        AppLog.Write($"Driver switch to {driver} ended with code {code}. {said}");
    }

    /// <summary>A badge row: link icon, name and address, a chip on the one sends go to.</summary>
    private ListViewItem Row(IBadgeTarget target, bool isSelected)
    {
        var grid = new Grid { ColumnSpacing = 14, Padding = new Thickness(4, 10, 4, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tile = new Border
        {
            Width = 40,
            Height = 40,
            CornerRadius = new CornerRadius(10),
            Background = Ui.Brush("AccentFillColorDefaultBrush"),
            Child = new FontIcon
            {
                Glyph = target.Link == BadgeLink.Bluetooth ? "\uE702" : "\uE88E",
                FontSize = 18,
                Foreground = Ui.Brush("TextOnAccentFillColorPrimaryBrush"),
            },
        };
        grid.Children.Add(tile);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        text.Children.Add(new TextBlock { Text = target.Name, Style = Ui.Style("BodyStrongTextBlockStyle") });
        text.Children.Add(new TextBlock { Text = target.Detail, Style = Ui.Style("SecondaryCaptionStyle") });
        if (target.Problem is not null || !target.Seen)
        {
            text.Children.Add(new TextBlock
            {
                Text = Loc.Get(target.Problem is not null ? "DeviceNeedsDriver" : "BadgeNotSeen"),
                Style = Ui.Style("SecondaryCaptionStyle"),
                Foreground = Ui.Brush("SystemFillColorCautionBrush"),
            });
        }
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (isSelected)
        {
            right.Children.Add(new Border
            {
                Style = Ui.Style("ChipStyle"),
                Child = new TextBlock { Text = Loc.Get("SendsHere"), Style = Ui.Style("ChipTextStyle") },
            });
        }
        if (target is BluetoothBadgeTarget)
        {
            var forget = new Button { Content = new FontIcon { Glyph = "\uE711", FontSize = 12 }, Padding = new Thickness(8), Tag = target };
            ToolTipService.SetToolTip(forget, Loc.Get("Forget"));
            AutomationProperties.SetName(forget, Loc.Get("Forget"));
            forget.Click += (_, _) => BadgeConnectionService.Instance.Forget(target);
            right.Children.Add(forget);
        }
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);

        return new ListViewItem { Content = grid, Tag = target, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    }

    private void RenderScan()
    {
        var service = BadgeConnectionService.Instance;
        ScanRing.IsActive = service.IsScanning;
        ScanButton.Content = Loc.Get(service.IsScanning ? "ScanStop" : "ScanStart");
        BluetoothStatus.Text = !service.BluetoothAvailable ? Loc.Get("BluetoothUnavailable")
            : service.IsScanning ? Loc.Get("BluetoothScanning")
            : Loc.Get("BluetoothIdle");
    }

    private void TargetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || TargetList.SelectedItem is not ListViewItem { Tag: IBadgeTarget target }) return;
        BadgeConnectionService.Instance.Selected = target;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        BadgeConnectionService.Instance.RefreshUsb();
        Render();
    }

    private void Scan_Click(object sender, RoutedEventArgs e)
    {
        var service = BadgeConnectionService.Instance;
        if (service.IsScanning) service.StopBluetoothScan();
        else service.StartBluetoothScan(TimeSpan.FromSeconds(30));
    }

    private void Brightness_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || BrightnessCombo.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        ProjectService.Instance.Current.Brightness = int.Parse(tag);
        ProjectService.Instance.MarkChanged();
    }

    private void Slow_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        SettingsService.Instance.Settings.SlowTransfer = SlowToggle.IsOn;
        SettingsService.Instance.Save();
        BadgeConnectionService.Instance.RefreshUsb(force: true);
    }

    private async void Test_Click(object sender, RoutedEventArgs e) =>
        await SendAsync(BadgeComposer.TestPattern(), "TestSent");

    private async void Blank_Click(object sender, RoutedEventArgs e) =>
        await SendAsync(BadgeComposer.Blank(), "BlankSent");

    private async Task SendAsync(IReadOnlyList<SlotPayload> slots, string doneKey)
    {
        ResultBar.IsOpen = false;
        try
        {
            await Sending.RunAsync(BadgeConnectionService.Instance.Selected?.Duration(slots), (progress, cancel) =>
                BadgeConnectionService.Instance.SendAsync(slots, ProjectService.Instance.Current.Brightness, progress, cancel));
            ResultBar.Severity = InfoBarSeverity.Success;
            ResultBar.Title = Loc.Get(doneKey);
            ResultBar.Message = "";
        }
        catch (BadgeException ex)
        {
            ResultBar.Severity = InfoBarSeverity.Error;
            ResultBar.Title = Loc.Get("SendFailedTitle");
            ResultBar.Message = ex.Message;
        }
        catch (OperationCanceledException)
        {
            ResultBar.Severity = InfoBarSeverity.Informational;
            ResultBar.Title = Loc.Get("SendCancelled");
            ResultBar.Message = "";
        }
        finally
        {
            ResultBar.IsOpen = true;
            Render();
        }
    }
}
