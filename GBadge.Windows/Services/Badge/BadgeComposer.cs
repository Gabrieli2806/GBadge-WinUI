namespace GBadge.Windows.Services.Badge;

public enum BadgeFormat
{
    /// <summary>The "wang" payload of the USB HID and Bluetooth badges (<see cref="BadgeProtocol"/>).</summary>
    Wang,

    /// <summary>PL2303 badges of the B1248W family, 4800 baud (<see cref="SerialBadgeProtocol"/>).</summary>
    B1248,

    /// <summary>PL2303 badges sold with the Mini LED software, 38400 baud (<see cref="MiniLedProtocol"/>).</summary>
    MiniLed,
}

/// <summary>What each kind of badge can do, so the editor can say what will not carry over.</summary>
public static class BadgeCapabilities
{
    public static bool SupportsMode(BadgeFormat format, BadgeMode mode) => format switch
    {
        BadgeFormat.MiniLed => MiniLedProtocol.Supports(mode),
        BadgeFormat.B1248 => SerialBadgeProtocol.Supports(mode),
        _ => true,
    };

    /// <summary>The effect an unsupported one plays as.</summary>
    public static BadgeMode Fallback(BadgeFormat format) => format == BadgeFormat.MiniLed ? BadgeMode.ScrollLeft : BadgeMode.Still;

    public static bool SupportsBorder(BadgeFormat format) => format != BadgeFormat.MiniLed;

    /// <summary>Only the "wang" badges take a brightness level; the PL2303 ones set it with a button.</summary>
    public static bool SupportsBrightness(BadgeFormat format) => format == BadgeFormat.Wang;

    /// <summary>
    /// The message as that kind of badge will really play it, for the preview:
    /// effects it lacks become its fallback, a border it cannot draw is dropped.
    /// On Mini LED badges "flash" is an effect of its own (code 44, the text held
    /// and blinking), so flashing replaces scrolling there.
    /// </summary>
    public static SlotPayload AsPlayed(SlotPayload slot, BadgeFormat format)
    {
        var mode = SupportsMode(format, slot.Mode) ? slot.Mode : Fallback(format);
        bool border = slot.Border && SupportsBorder(format);
        if (format == BadgeFormat.MiniLed && slot.Flash && mode != BadgeMode.DropDown) mode = BadgeMode.Still;
        return slot with { Mode = mode, Border = border };
    }

    /// <summary>Preview milliseconds per step for 1 (slowest) to 8 (fastest), before the user's sync factor.</summary>
    private static readonly int[] WangSteps = [140, 110, 85, 65, 50, 38, 28, 20];

    /// <summary>Mini LED badges have five speeds; GBadge's eight are mapped onto them (<see cref="MiniLedProtocol.SpeedCode"/>).</summary>
    private static readonly int[] MiniLedSteps = [140, 95, 60, 38, 22];

    /// <summary>
    /// How long the preview holds each step, so it moves like the badge.
    /// <paramref name="speedFactor"/> is the user's sync setting: 1 as measured,
    /// above 1 faster.
    /// </summary>
    public static int StepMs(BadgeFormat format, int speed, double speedFactor = 1)
    {
        int s = Math.Clamp(speed, BadgeMessage.MinSpeed, BadgeMessage.MaxSpeed);
        double ms = format == BadgeFormat.MiniLed
            ? MiniLedSteps[MiniLedProtocol.SpeedCode(s) - '1']
            : WangSteps[s - 1];
        return Math.Max(5, (int)Math.Round(ms / Math.Clamp(speedFactor, 0.25, 4)));
    }
}

/// <summary>A project rendered into slots, with what it takes on each kind of badge.</summary>
public sealed record ComposedBadge(IReadOnlyList<SlotPayload> Slots, int WangPayloadBytes, int B1248WidthBytes,
    int MiniLedStoredTiles, int MiniLedLongestTiles)
{
    public int MessageCount => Slots.Count;

    /// <summary>How full the badge's memory would be, 1 = exactly full.</summary>
    public double Usage(BadgeFormat format) => format switch
    {
        BadgeFormat.B1248 => B1248WidthBytes / (double)SerialBadgeProtocol.MaxWidthBytes,
        BadgeFormat.MiniLed => Math.Max(MiniLedStoredTiles / (double)MiniLedProtocol.MaxStoredTiles,
            MiniLedLongestTiles / (double)MiniLedProtocol.MaxTilesPerMessage),
        _ => WangPayloadBytes / (double)BadgeProtocol.MaxPayload,
    };

    public bool FitsOn(BadgeFormat format) => Usage(format) <= 1;
}

/// <summary>
/// From a project to what one send writes. Empty slots are left out and the
/// rest move up, because the firmware plays messages in order and stops at the
/// first one with no length.
/// </summary>
public static class BadgeComposer
{
    public static SlotPayload ToSlot(BadgeMessage message)
    {
        var bitmap = MessageRenderer.Render(message);
        if (message.Mode == BadgeMode.Animation && bitmap.Width % BadgeMessage.AnimationFrameWidth != 0)
        {
            // Animation steps through whole 48-column frames; a partial one would be cut.
            bitmap = bitmap.Clone();
            int frames = (bitmap.Width + BadgeMessage.AnimationFrameWidth - 1) / BadgeMessage.AnimationFrameWidth;
            bitmap.Resize(Math.Max(1, frames) * BadgeMessage.AnimationFrameWidth);
        }
        return new SlotPayload(bitmap, message.Mode, message.Speed, message.Flash, message.Border);
    }

    public static List<SlotPayload> Slots(BadgeProject project)
    {
        var slots = new List<SlotPayload>(BadgeProject.SlotCount);
        foreach (var message in project.Messages)
        {
            if (!message.HasContent) continue;
            var slot = ToSlot(message);
            if (slot.Bitmap.Width > 0) slots.Add(slot);
        }
        return slots;
    }

    public static ComposedBadge Compose(BadgeProject project)
    {
        var slots = Slots(project);
        int wang = BadgeProtocol.HeaderSize + BadgeProtocol.DataSize(slots.Select(s => s.Bitmap));
        wang = (wang + BadgeProtocol.ReportSize - 1) / BadgeProtocol.ReportSize * BadgeProtocol.ReportSize;
        var (tiles, longest) = MiniLedProtocol.Measure(slots);
        return new ComposedBadge(slots, wang, SerialBadgeProtocol.TotalWidthBytes(slots), tiles, longest);
    }

    /// <summary>Whether the slots fit on a badge of that format, checked right before sending.</summary>
    public static bool Fits(IReadOnlyList<SlotPayload> slots, BadgeFormat format) => format switch
    {
        BadgeFormat.B1248 => SerialBadgeProtocol.TotalWidthBytes(slots) <= SerialBadgeProtocol.MaxWidthBytes,
        BadgeFormat.MiniLed => MiniLedProtocol.Fits(slots),
        _ => BadgeProtocol.HeaderSize + BadgeProtocol.DataSize(slots.Select(s => s.Bitmap)) <= BadgeProtocol.MaxPayload,
    };

    /// <summary>The resource key of the "too long" message for a format.</summary>
    public static string TooLargeKey(BadgeFormat format) => format switch
    {
        BadgeFormat.MiniLed => "ErrorTooLargeMiniLed",
        BadgeFormat.B1248 => "ErrorTooLargeSerial",
        _ => "ErrorTooLarge",
    };

    /// <summary>Every LED on, for checking the badge and its dead pixels.</summary>
    public static IReadOnlyList<SlotPayload> TestPattern()
    {
        var full = new BadgeBitmap(48);
        full.Invert();
        return [new SlotPayload(full, BadgeMode.Still, 5, false, false)];
    }

    /// <summary>One dark still message: the closest the firmware has to "erase".</summary>
    public static IReadOnlyList<SlotPayload> Blank() =>
        [new SlotPayload(new BadgeBitmap(48), BadgeMode.Still, 5, false, false)];
}
