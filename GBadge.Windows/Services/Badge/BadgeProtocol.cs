namespace GBadge.Windows.Services.Badge;

/// <summary>What one slot contributes to a send: its pixels and how to show them.</summary>
public readonly record struct SlotPayload(BadgeBitmap Bitmap, BadgeMode Mode, int Speed, bool Flash, bool Border);

/// <summary>
/// The payload the 11x44 "LED name badge" firmware takes, identical over USB
/// HID (VID 0416, PID 5020) and Bluetooth LE (service FEE0). Reverse-engineered
/// by the open-source led-name-badge-ls32 and Badge Magic projects; layout of
/// the 64-byte header:
/// <code>
///  0..4   "wang" and a zero
///  5      brightness: 0x00 = 100 %, 0x10 = 75 %, 0x20 = 50 %, 0x40 = 25 %
///  6      flash, one bit per message (bit 0 = message 1)
///  7      border ("marquee"), one bit per message
///  8..15  per message: (speed - 1) in the high nibble, mode in the low nibble
///  16..31 per message: length in 8-column groups, big-endian
///  38..43 timestamp: year % 100, month, day, hour, minute, second
/// </code>
/// followed by every message's bitmap (<see cref="BadgeBitmap.ToBadgeBytes"/>)
/// back to back, the whole thing padded with zeros to a multiple of 64.
/// </summary>
public static class BadgeProtocol
{
    public const int HeaderSize = 64;
    public const int ReportSize = 64;

    /// <summary>The firmware's buffer; a bigger payload is cut off on the badge.</summary>
    public const int MaxPayload = 8192;

    public static int BrightnessByte(int percent) => percent switch
    {
        <= 25 => 0x40,
        <= 50 => 0x20,
        <= 75 => 0x10,
        _ => 0x00,
    };

    /// <summary>Bytes the bitmaps take on the badge, without the header or padding.</summary>
    public static int DataSize(IEnumerable<BadgeBitmap> bitmaps)
    {
        int total = 0;
        foreach (var b in bitmaps) total += (b.Width + 7) / 8 * BadgeBitmap.Rows;
        return total;
    }

    public static byte[] Build(IReadOnlyList<SlotPayload> slots, int brightnessPercent, DateTime now)
    {
        if (slots.Count > BadgeProject.SlotCount)
            throw new ArgumentException($"The badge holds {BadgeProject.SlotCount} messages.", nameof(slots));

        var data = new List<byte[]>(slots.Count);
        var header = new byte[HeaderSize];
        "wang"u8.CopyTo(header);
        header[5] = (byte)BrightnessByte(brightnessPercent);

        // Slots the user left empty still need a sane speed/mode byte.
        for (int i = 0; i < BadgeProject.SlotCount; i++) header[8 + i] = 0x40;

        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            var bytes = slot.Bitmap.ToBadgeBytes();
            data.Add(bytes);
            int groups = bytes.Length / BadgeBitmap.Rows;

            if (slot.Flash) header[6] |= (byte)(1 << i);
            if (slot.Border) header[7] |= (byte)(1 << i);
            int speed = Math.Clamp(slot.Speed, BadgeMessage.MinSpeed, BadgeMessage.MaxSpeed) - 1;
            header[8 + i] = (byte)((speed << 4) | ((int)slot.Mode & 0x0F));
            header[16 + 2 * i] = (byte)(groups >> 8);
            header[17 + 2 * i] = (byte)groups;
        }

        header[38] = (byte)(now.Year % 100);
        header[39] = (byte)now.Month;
        header[40] = (byte)now.Day;
        header[41] = (byte)now.Hour;
        header[42] = (byte)now.Minute;
        header[43] = (byte)now.Second;

        int size = HeaderSize + data.Sum(d => d.Length);
        size = (size + ReportSize - 1) / ReportSize * ReportSize;
        var payload = new byte[size];
        header.CopyTo(payload, 0);
        int at = HeaderSize;
        foreach (var d in data)
        {
            d.CopyTo(payload, at);
            at += d.Length;
        }
        return payload;
    }
}
