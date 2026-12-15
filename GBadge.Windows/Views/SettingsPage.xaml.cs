using Microsoft.UI.Xaml.Shapes;

namespace GBadge.Windows.Views;

public sealed partial class SettingsPage : Page
{
    /// <summary>The colours LED badges are sold in, plus white.</summary>
    private static readonly (string Key, string Hex)[] LedColors =
    [
        ("ColorRed", "#FF3B30"),
        ("ColorOrange", "#FF8A1F"),
        ("ColorYellow", "#FFD60A"),
        ("ColorGreen", "#30D158"),
        ("ColorBlue", "#2F7BFF"),
        ("ColorPink", "#FF3B9A"),
        ("ColorWhite", "#F2F2F7"),
    ];

    private bool _loading = true;

    public SettingsPage()
    {
        InitializeComponent();
        var settings = SettingsService.Instance.Settings;

        foreach (var (key, hex) in LedColors)
        {
            var swatch = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            swatch.Children.Add(new Ellipse { Width = 12, Height = 12, Fill = new SolidColorBrush(LedPainter.ParseColor(hex)) });
            swatch.Children.Add(new TextBlock { Text = Loc.Get(key) });
            var item = new ComboBoxItem { Content = swatch, Tag = hex };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, Loc.Get(key));
            LedColorCombo.Items.Add(item);
        }
        Select(LedColorCombo, settings.LedColor);
        // A card declared in XAML gets no automation name from its header: screen readers would say "combo box".
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(LedColorCard, Loc.Get("LedColor.Header"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(LedColorCombo, Loc.Get("LedColor.Header"));

        Appearance.Changed += (theme, backdrop) =>
        {
            var s = SettingsService.Instance.Settings;
            s.ThemeMode = theme.ToString();
            s.BackdropType = backdrop.ToString();
            SettingsService.Instance.Save();
        };

        AgentsHost.Children.Add(new McpSettingsCard(McpCardHostFactory.For(BadgeMcp.Host, "GBadge",
            about: "GBadge sends text and pictures to an LED name badge I have plugged in or paired over Bluetooth.",
            firstCalls: "Once connected, call get_badge and tell me which badge you can see and what it is set to show.",
            enabled: () => SettingsService.Instance.Settings.McpEnabled,
            setEnabled: BadgeMcp.SetEnabled)));

        About.Options = new AboutOptions
        {
            AppName = "GBadge",
            Tagline = Loc.Get("AboutTagline"),
            Note = Loc.Get("AboutNote"),
        };
        _loading = false;
    }

    private static void Select(ComboBox combo, string tag) =>
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, tag, StringComparison.OrdinalIgnoreCase))
            ?? combo.Items[0];

    private void LedColor_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // The Messages page picks the colour up when it is shown again.
        if (_loading || LedColorCombo.SelectedItem is not ComboBoxItem { Tag: string hex }) return;
        SettingsService.Instance.Settings.LedColor = hex;
        SettingsService.Instance.Save();
    }
}
