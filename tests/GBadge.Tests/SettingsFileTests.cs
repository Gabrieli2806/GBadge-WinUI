using System.Text.Json;
using GBadge.Windows.Models;

namespace GBadge.Tests;

/// <summary>
/// Existing users' settings.json must keep loading. G2806.Common's JsonSettingsStore reads the file with
/// default options and WriteIndented (the options GBadge always used), so the same options are used here;
/// the library has its own fixture test of the store itself (G2806.Common.Tests, Fixtures\GBadge).
/// </summary>
public class SettingsFileTests
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private static string FixtureText() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "settings.json"));

    [Fact]
    public void A_real_settings_file_loads_value_by_value()
    {
        var s = JsonSerializer.Deserialize<AppSettings>(FixtureText(), Options)!;

        Assert.Equal("System", s.ThemeMode);
        Assert.Equal("Mica", s.BackdropType);
        Assert.Equal("#FF3B30", s.LedColor);
        Assert.False(s.SlowTransfer);
        Assert.Equal(SerialProtocolChoice.MiniLed, s.SerialProtocol);
        Assert.Equal(0.66, Assert.Single(s.PreviewSpeed, pair => pair.Key == "MiniLed").Value);
        Assert.Null(s.LastBluetoothAddress);
        Assert.Null(s.LastBluetoothName);
        Assert.Equal(@"C:\Users\user\Documents\hello.gbadge", s.LastFilePath);
    }

    [Fact]
    public void Saving_writes_the_same_text_back_plus_new_keys()
    {
        // The fixture predates the MCP switch (1.0.7): a save keeps every old key and value, in the same
        // order and format, and only appends the new key with its default (off).
        var text = FixtureText().ReplaceLineEndings("\n").TrimEnd();
        var s = JsonSerializer.Deserialize<AppSettings>(text, Options)!;
        Assert.False(s.McpEnabled);

        var expected = text[..text.LastIndexOf('}')].TrimEnd() + ",\n  \"McpEnabled\": false\n}";
        Assert.Equal(expected, JsonSerializer.Serialize(s, Options).ReplaceLineEndings("\n").TrimEnd());
    }
}
