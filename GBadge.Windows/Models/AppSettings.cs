namespace GBadge.Windows.Models;

public sealed class AppSettings
{
    public string ThemeMode { get; set; } = "System";

    public string BackdropType { get; set; } = "Mica";

    /// <summary>Colour of the lit LEDs in the preview, to match the badge in hand.</summary>
    public string LedColor { get; set; } = "#FF3B30";

    /// <summary>Waits between USB reports, for badges that drop data when written quickly.</summary>
    public bool SlowTransfer { get; set; }

    /// <summary>Which protocol PL2303 badges get; Auto asks the badge.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public SerialProtocolChoice SerialProtocol { get; set; } = SerialProtocolChoice.Auto;

    /// <summary>
    /// The preview speed the user matched to each kind of badge ("Wang",
    /// "MiniLed", "B1248"): 1 as built in, above 1 faster.
    /// </summary>
    public Dictionary<string, double> PreviewSpeed { get; set; } = [];

    /// <summary>The last Bluetooth badge, so it is found again without a scan.</summary>
    public ulong? LastBluetoothAddress { get; set; }

    public string? LastBluetoothName { get; set; }

    /// <summary>The .gbadge file the design came from, if any.</summary>
    public string? LastFilePath { get; set; }

    /// <summary>"Let AI agents use GBadge" (MCP on 127.0.0.1:47881). Off until the user turns it on.</summary>
    public bool McpEnabled { get; set; }
}
