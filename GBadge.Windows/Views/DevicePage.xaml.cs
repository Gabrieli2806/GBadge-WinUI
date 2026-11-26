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
        bool busy = service.IsSending;
        TestButton.IsEnabled = BlankButton.IsEnabled = !busy && selected is not null;

        var problem = targets.Select(t => t.Problem).FirstOrDefault(p => p is not null);
        DriverBar.Message = problem ?? "";
        DriverBar.IsOpen = problem is not null && !_switching;

        // The driver card appears for PL2303 badges only, on whichever driver they are.
        bool onWinUsb = targets.Any(t => t is WinUsbSerialBadgeTarget);
        bool onProlific = targets.Any(t => t is SerialBadgeTarget);
        DriverCard.Visibility = onWinUsb || onProlific ? Visibility.Visible : Visibility.Collapsed;
        DriverCardStatus.Text = Loc.Get(onWinUsb ? "DriverOnWinUsb" : problem is not null ? "DriverOnProlificBlocked" : "DriverOnProlific");
        UseWinUsbButton.IsEnabled = onProlific && !_switching && !busy;
        UseProlificButton.IsEnabled = onWinUsb && !_switching && !busy;
        DriverRing.IsActive = _switching;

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

    private bool _switching;

    private async void UseWinUsb_Click(object sender, RoutedEventArgs e) => await SwitchDriverAsync("WinUsb");

    private async void UseProlific_Click(object sender, RoutedEventArgs e) => await SwitchDriverAsync("Prolific");

    /// <summary>
    /// Runs Tools\pl2303-driver.ps1 elevated (one UAC prompt). It only touches
    /// devices with VID 067B and PID 2303, and undoes a switch that fails halfway.
    /// </summary>
    private async Task SwitchDriverAsync(string driver)
    {
        var script = Path.Combine(AppContext.BaseDirectory, "Tools", "pl2303-driver.ps1");
        _switching = true;
        Render();
        ResultBar.IsOpen = false;
        int code;
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\" -Driver {driver}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
            };
            using var process = System.Diagnostics.Process.Start(start);
            if (process is null) return;
            await process.WaitForExitAsync();
            code = process.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            code = -1;      // the UAC prompt was declined
        }
        catch (Exception ex)
        {
            App.Log($"Driver switch failed to start: {ex}");
            code = 1;
        }
        finally
        {
            _switching = false;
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
            _ => "DriverSwitchFailed",
        });
        ResultBar.Message = "";
        ResultBar.IsOpen = true;
        Render();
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
            Background = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"],
            Child = new FontIcon
            {
                Glyph = target.Link == BadgeLink.Bluetooth ? "" : "",
                FontSize = 18,
                Foreground = (Brush)Application.Current.Resources["TextOnAccentFillColorPrimaryBrush"],
            },
        };
        grid.Children.Add(tile);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        text.Children.Add(new TextBlock { Text = target.Name, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
        text.Children.Add(new TextBlock { Text = target.Detail, Style = (Style)Application.Current.Resources["SecondaryCaptionStyle"] });
        if (target.Problem is not null)
        {
            text.Children.Add(new TextBlock
            {
                Text = Loc.Get("DeviceNeedsDriver"),
                Style = (Style)Application.Current.Resources["SecondaryCaptionStyle"],
                Foreground = (Brush)Application.Current.Resources["SystemFillColorCautionBrush"],
            });
        }
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (isSelected)
        {
            right.Children.Add(new Border
            {
                Style = (Style)Application.Current.Resources["ChipStyle"],
                Child = new TextBlock { Text = Loc.Get("SendsHere"), Style = (Style)Application.Current.Resources["ChipTextStyle"] },
            });
        }
        if (target is BluetoothBadgeTarget)
        {
            var forget = new Button { Content = new FontIcon { Glyph = "", FontSize = 12 }, Padding = new Thickness(8), Tag = target };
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
        SendProgress.Value = 0;
        SendProgress.Visibility = Visibility.Visible;
        ResultBar.IsOpen = false;
        try
        {
            await BadgeConnectionService.Instance.SendAsync(slots, ProjectService.Instance.Current.Brightness,
                new Progress<double>(p => SendProgress.Value = p));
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
        finally
        {
            SendProgress.Visibility = Visibility.Collapsed;
            ResultBar.IsOpen = true;
            Render();
        }
    }
}
