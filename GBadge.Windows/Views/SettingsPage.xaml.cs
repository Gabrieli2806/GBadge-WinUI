using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel;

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
        Select(ThemeCombo, settings.ThemeMode);
        Select(BackdropCombo, settings.BackdropType);

        foreach (var (key, hex) in LedColors)
        {
            var swatch = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            swatch.Children.Add(new Ellipse { Width = 12, Height = 12, Fill = new SolidColorBrush(LedPainter.ParseColor(hex)) });
            swatch.Children.Add(new TextBlock { Text = Loc.Get(key) });
            LedColorCombo.Items.Add(new ComboBoxItem { Content = swatch, Tag = hex });
        }
        Select(LedColorCombo, settings.LedColor);

        try
        {
            var v = Package.Current.Id.Version;
            VersionText.Text = Loc.GetFormat("VersionFormat", $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}");
        }
        catch
        {
        }
        _loading = false;
    }

    private static void Select(ComboBox combo, string tag) =>
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals((string)i.Tag, tag, StringComparison.OrdinalIgnoreCase))
            ?? combo.Items[0];

    private void Theme_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeCombo.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        SettingsService.Instance.Settings.ThemeMode = tag;
        SettingsService.Instance.Save();
        ThemeService.Instance.ApplyTheme(tag);
    }

    private void Backdrop_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || BackdropCombo.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        SettingsService.Instance.Settings.BackdropType = tag;
        SettingsService.Instance.Save();
        ThemeService.Instance.ApplyBackdrop(tag);
    }

    private void LedColor_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // The Messages page picks the colour up when it is shown again.
        if (_loading || LedColorCombo.SelectedItem is not ComboBoxItem { Tag: string hex }) return;
        SettingsService.Instance.Settings.LedColor = hex;
        SettingsService.Instance.Save();
    }
}
