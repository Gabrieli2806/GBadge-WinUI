namespace GBadge.Windows.Models;

/// <summary>How the badge shows a message. The numbers are the firmware's own mode codes.</summary>
public enum BadgeMode
{
    ScrollLeft = 0,
    ScrollRight = 1,
    ScrollUp = 2,
    ScrollDown = 3,
    Still = 4,
    Animation = 5,
    DropDown = 6,
    Curtain = 7,
    Laser = 8,
}

public enum ContentKind
{
    Text,
    Drawing,
}

/// <summary>One of the badge's eight message slots, as the user designed it.</summary>
public sealed class BadgeMessage
{
    public const int MinSpeed = 1;
    public const int MaxSpeed = 8;

    /// <summary>The frame width the firmware steps through in animation mode.</summary>
    public const int AnimationFrameWidth = 48;

    /// <summary>The built-in pixel font; anything else is an installed font family name.</summary>
    public const string BuiltInFont = "builtin";

    public ContentKind Kind { get; set; } = ContentKind.Text;

    public string Text { get; set; } = "";

    public string Font { get; set; } = BuiltInFont;

    /// <summary>Pixel size for installed fonts. The built-in font is always 7 rows tall.</summary>
    public int FontSize { get; set; } = 11;

    public bool Bold { get; set; }

    /// <summary>Rows to move the text down (positive) or up (negative).</summary>
    public int VerticalOffset { get; set; }

    /// <summary>Dark columns between letters.</summary>
    public int LetterSpacing { get; set; } = 1;

    /// <summary>Lit background, dark letters.</summary>
    public bool Invert { get; set; }

    /// <summary>Columns of the hand-drawn picture, base64 (see <see cref="BadgeBitmap.ToBase64"/>).</summary>
    public string? Drawing { get; set; }

    public BadgeMode Mode { get; set; } = BadgeMode.ScrollLeft;

    public int Speed { get; set; } = 5;

    public bool Flash { get; set; }

    /// <summary>The firmware's moving dotted frame ("marquee").</summary>
    public bool Border { get; set; }

    public BadgeMessage Clone() => (BadgeMessage)MemberwiseClone();

    [JsonIgnore]
    public bool HasContent => Kind == ContentKind.Text
        ? !string.IsNullOrWhiteSpace(Text)
        : !BadgeBitmap.FromBase64(Drawing).IsBlank;
}

/// <summary>The design is fine, but only a later version of the app can read it.</summary>
public sealed class NewerDesignException(int version) : Exception($"The design has version {version}.");

/// <summary>A whole badge: what a .gbadge file holds and what one send writes.</summary>
public sealed class BadgeProject
{
    public const int SlotCount = 8;

    /// <summary>The newest <see cref="Version"/> this app reads.</summary>
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>25, 50, 75 or 100: the only levels the firmware has.</summary>
    public int Brightness { get; set; } = 100;

    public List<BadgeMessage> Messages { get; set; } = [];

    /// <summary>
    /// How a .gbadge file and the autosave are written: indented, enums by name ("Kind": "Text").
    /// Here, not in ProjectService: that class's static Instance was built before its own options field
    /// was set, so every autosave failed to load with null options (the enum converter missing).
    /// </summary>
    public static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => System.Text.Json.JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Reads a .gbadge file's text; the result is normalized (eight slots). Throws on bad JSON.</summary>
    /// <exception cref="NewerDesignException">A later version of the app wrote it.</exception>
    public static BadgeProject? FromJson(string json)
    {
        // Looked up first: what a newer version added may not fit the types below, and would pass for damage.
        using (var document = System.Text.Json.JsonDocument.Parse(json))
        {
            if (document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && document.RootElement.TryGetProperty(nameof(Version), out var version)
                && version.ValueKind == System.Text.Json.JsonValueKind.Number
                && version.TryGetInt32(out int number) && number > CurrentVersion)
                throw new NewerDesignException(number);
        }

        var project = System.Text.Json.JsonSerializer.Deserialize<BadgeProject>(json, JsonOptions);
        project?.Normalize();
        return project;
    }

    /// <summary>Always exactly eight slots, whatever the file held.</summary>
    public void Normalize()
    {
        Messages ??= [];
        if (Messages.Count > SlotCount) Messages.RemoveRange(SlotCount, Messages.Count - SlotCount);
        while (Messages.Count < SlotCount) Messages.Add(new BadgeMessage());
        foreach (var m in Messages)
        {
            m.Text ??= "";
            m.Font = string.IsNullOrWhiteSpace(m.Font) ? BadgeMessage.BuiltInFont : m.Font;
            m.Speed = Math.Clamp(m.Speed, BadgeMessage.MinSpeed, BadgeMessage.MaxSpeed);
            m.FontSize = Math.Clamp(m.FontSize, 6, 32);
            m.LetterSpacing = Math.Clamp(m.LetterSpacing, 0, 4);
            m.VerticalOffset = Math.Clamp(m.VerticalOffset, -8, 8);
            if (!Enum.IsDefined(m.Mode)) m.Mode = BadgeMode.ScrollLeft;
        }
        Brightness = Brightness switch { <= 25 => 25, <= 50 => 50, <= 75 => 75, _ => 100 };
    }

    /// <summary>The design a first start shows. The app passes the greeting in the
    /// user's language; this file is also built into the tests, which have no resources.</summary>
    public static BadgeProject CreateDefault(string greeting = "Hello! :heart:")
    {
        var project = new BadgeProject();
        project.Messages.Add(new BadgeMessage { Text = greeting, Mode = BadgeMode.ScrollLeft });
        project.Normalize();
        return project;
    }
}
