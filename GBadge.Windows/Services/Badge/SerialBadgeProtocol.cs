namespace GBadge.Windows.Services.Badge;

/// <summary>
/// The protocol of the older "B1248W" family: badges with a mini-USB port and
/// two buttons on the back whose USB chip is a Prolific PL2303 serial bridge
/// (VID 067B, PID 2303), in 44 x 11 or 48 x 12. Taken from Dirk Reiners'
/// open-source LEDBadgeProgrammer (ledbadge.py); a send is, at 4800 baud 8N1:
/// <code>
///  "Hello"                                   then 50 ms
///  42-byte header                            then 500 ms
///  12 rows, each the full width of every message side by side,
///  one byte per 8 columns (leftmost column in the high bit),
///  90 ms after each row and 500 ms at every 256 bytes
/// </code>
/// Header: byte 0 is zero; bytes 1..8 are one per slot,
/// <c>marquee 0x80 | speed &lt;&lt; 4 | blink 0x08 | effect</c>; bytes 9..40 are
/// four per slot, <c>[previous width, 0x08, offset, 0x00]</c> in bytes; byte 41
/// is zero. Unused slots repeat the last effect byte and point at the end.
/// No checksum and no end marker.
/// </summary>
public static class SerialBadgeProtocol
{
    public const int BaudRate = 4800;
    public const int HeaderSize = 42;

    /// <summary>The firmware always takes 12 rows; an 11-row badge ignores the last.</summary>
    public const int RowsSent = 12;

    /// <summary>Widths and offsets are single bytes, so all messages together fit in 255 bytes (2040 columns).</summary>
    public const int MaxWidthBytes = 255;

    public static ReadOnlySpan<byte> Hello => "Hello"u8;

    /// <summary>
    /// The firmware has eight effects (3 bits): the same codes as the newer
    /// badges for 0..7. Laser does not exist on these badges and plays as still.
    /// </summary>
    public static int EffectCode(BadgeMode mode) => mode switch
    {
        BadgeMode.Laser => (int)BadgeMode.Still,
        _ => (int)mode & 0x07,
    };

    public static bool Supports(BadgeMode mode) => mode != BadgeMode.Laser;

    public static int WidthBytes(BadgeBitmap bitmap) => (bitmap.Width + 7) / 8;

    public static int TotalWidthBytes(IEnumerable<SlotPayload> slots) => slots.Sum(s => WidthBytes(s.Bitmap));

    public static byte[] Header(IReadOnlyList<SlotPayload> slots)
    {
        if (slots.Count > BadgeProject.SlotCount)
            throw new ArgumentException($"The badge holds {BadgeProject.SlotCount} messages.", nameof(slots));
        if (TotalWidthBytes(slots) > MaxWidthBytes)
            throw new ArgumentException("The messages are wider than the badge can address.", nameof(slots));

        var header = new byte[HeaderSize];
        int at = 1 + BadgeProject.SlotCount;
        int lastWidth = 0, offset = 0;
        byte effect = 0;

        for (int i = 0; i < BadgeProject.SlotCount; i++)
        {
            if (i < slots.Count)
            {
                var slot = slots[i];
                int speed = Math.Clamp(slot.Speed, BadgeMessage.MinSpeed, BadgeMessage.MaxSpeed) - 1;
                int code = EffectCode(slot.Mode) | (speed << 4);
                if (slot.Flash) code |= 0x08;
                if (slot.Border) code |= 0x80;
                effect = (byte)code;
            }
            header[1 + i] = effect;

            header[at++] = (byte)lastWidth;
            header[at++] = 0x08;
            header[at++] = (byte)offset;
            header[at++] = 0x00;

            if (i < slots.Count)
            {
                int width = WidthBytes(slots[i].Bitmap);
                lastWidth = width;
                offset += width;
            }
            else
            {
                lastWidth = 0;
            }
        }
        // header[41] stays zero: the stop byte.
        return header;
    }

    /// <summary>Row-major pixels: row 0 of every message, then row 1, and so on.</summary>
    public static byte[][] Rows(IReadOnlyList<SlotPayload> slots)
    {
        int total = TotalWidthBytes(slots);
        var rows = new byte[RowsSent][];
        for (int y = 0; y < RowsSent; y++)
        {
            var row = new byte[total];
            int at = 0;
            foreach (var slot in slots)
            {
                var bitmap = slot.Bitmap;
                int width = WidthBytes(bitmap);
                if (y < BadgeBitmap.Rows)
                {
                    for (int g = 0; g < width; g++)
                    {
                        int b = 0;
                        for (int bit = 0; bit < 8; bit++)
                            if (bitmap[g * 8 + bit, y]) b |= 0x80 >> bit;
                        row[at + g] = (byte)b;
                    }
                }
                at += width;
            }
            rows[y] = row;
        }
        return rows;
    }

    /// <summary>
    /// The writes and pauses of one send, in order: the original tool pauses
    /// after the greeting, after the header, after each row, and in the middle
    /// of a row whenever 256 pixel bytes have gone out. The badge drops data
    /// without them.
    /// </summary>
    /// <summary>Plays <see cref="Script"/> through <paramref name="write"/>, pausing as it says. <paramref name="cancel"/> only counts before the first write.</summary>
    public static void Run(IReadOnlyList<SlotPayload> slots, Action<byte[]> write, IProgress<double>? progress, CancellationToken cancel)
    {
        var script = Script(slots).ToList();
        int total = script.Sum(s => s.Bytes.Length), done = 0;
        cancel.ThrowIfCancellationRequested();
        foreach (var (bytes, pause) in script)
        {
            write(bytes);
            done += bytes.Length;
            progress?.Report(done / (double)total);
            Thread.Sleep(pause);
        }
    }

    public static IEnumerable<(byte[] Bytes, int PauseMs)> Script(IReadOnlyList<SlotPayload> slots)
    {
        yield return (Hello.ToArray(), 50);
        yield return (Header(slots), 500);

        int sent = 0;
        foreach (var row in Rows(slots))
        {
            if (sent + row.Length < 256)
            {
                yield return (row, 90);
                sent += row.Length;
            }
            else
            {
                int first = 256 - sent;
                yield return (row[..first], 500);
                yield return (row[first..], 90);
                sent = row.Length - first;
            }
        }
    }
}
