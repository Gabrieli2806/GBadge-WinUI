namespace GBadge.Windows.Services.Badge;

/// <summary>
/// The "Mini LED" protocol: PL2303 badges sold with the vendor's Mini LED
/// software, the kind GBadge was tested on. Reimplemented from the published
/// description in Kerry Schwab's Device::MiniLED (Perl, Artistic License 2.0);
/// no code is copied. At 38400 baud 8N1, every packet 200 ms apart:
/// <code>
///  00                                  wakes the badge
///  02 31 AA BB [64 bytes] SUM          a data packet: address AA BB, SUM = (sum of
///                                      every byte after 02) &amp; 0xFF
///  02 33 MM                            show the messages in bit mask MM, last
/// </code>
/// Message N (1..8) lives at 06+(N-1) 00/40/80/C0. Its first packet starts with
/// <c>speed ('1'..'5'), '1', effect, length</c> then 60 bytes, the other three
/// carry 64 bytes each: 252 bytes of text, zero-padded. The badge draws ASCII
/// text with its own font; two bytes 80 nn / 81 nn in the text instead point at
/// a 12 x 12 picture tile stored from address 0E00 on (24 bytes per tile, 12 rows
/// of two bytes, leftmost column in the high bit), so GBadge sends every message
/// as tiles of the exact preview pixels. The badge echoes every byte it gets.
/// </summary>
public static class MiniLedProtocol
{
    public const int BaudRate = 38400;
    public const int PacketDelayMs = 200;
    public const int TileSize = 12;
    private const int TileBytes = TileSize * 2;
    private const int TextBytes = 252;
    private const int TileBase = 0x0E00;

    /// <summary>
    /// Tiles a message can reference: its text holds two bytes per tile. 126
    /// tiles are 1,512 columns.
    /// </summary>
    public const int MaxTilesPerMessage = TextBytes / 2;

    /// <summary>
    /// Distinct tiles all messages share. The vendor documents room for two
    /// 12 x 384 pictures, which is 64 tiles; identical tiles (blank ones above
    /// all) are stored once.
    /// </summary>
    public const int MaxStoredTiles = 64;

    /// <summary>The badge's own effects: hold, scroll, snow, flash, hold + flash.</summary>
    public static byte EffectCode(BadgeMode mode, bool flash) => mode switch
    {
        BadgeMode.Still => flash ? (byte)0x45 : (byte)0x41,
        BadgeMode.DropDown => 0x43,
        _ when flash => 0x44,
        _ => 0x42,
    };

    /// <summary>Scroll, hold and snow are real effects; the rest play as scroll.</summary>
    public static bool Supports(BadgeMode mode) => mode is BadgeMode.ScrollLeft or BadgeMode.Still or BadgeMode.DropDown;

    /// <summary>GBadge's speeds 1..8 onto the badge's 1..5.</summary>
    public static byte SpeedCode(int speed)
    {
        int s = Math.Clamp(speed, BadgeMessage.MinSpeed, BadgeMessage.MaxSpeed);
        return (byte)('1' + (int)Math.Round((s - 1) * 4 / 7.0));
    }

    /// <summary>Distinct tiles and per-message tile counts, for capacity checks.</summary>
    public static (int StoredTiles, int LongestMessageTiles) Measure(IReadOnlyList<SlotPayload> slots)
    {
        var seen = new HashSet<string>();
        int longest = 0;
        foreach (var slot in slots)
        {
            var tiles = Tiles(slot.Bitmap);
            longest = Math.Max(longest, tiles.Count);
            foreach (var t in tiles) seen.Add(Convert.ToHexString(t));
        }
        return (seen.Count, longest);
    }

    public static bool Fits(IReadOnlyList<SlotPayload> slots)
    {
        var (stored, longest) = Measure(slots);
        return slots.Count <= BadgeProject.SlotCount && stored <= MaxStoredTiles && longest <= MaxTilesPerMessage;
    }

    /// <summary>
    /// A bitmap cut into 12-column tiles, 12 rows each: the badge's 11 visible
    /// rows on top and one dark row below, as it is 12 rows inside.
    /// </summary>
    public static List<byte[]> Tiles(BadgeBitmap bitmap)
    {
        int count = Math.Max(1, (bitmap.Width + TileSize - 1) / TileSize);
        var tiles = new List<byte[]>(count);
        for (int t = 0; t < count; t++)
        {
            var tile = new byte[TileBytes];
            for (int row = 0; row < TileSize; row++)
            {
                int bits = 0;
                for (int col = 0; col < TileSize; col++)
                    if (bitmap[t * TileSize + col, row]) bits |= 0x8000 >> col;
                tile[row * 2] = (byte)(bits >> 8);
                tile[row * 2 + 1] = (byte)bits;
            }
            tiles.Add(tile);
        }
        return tiles;
    }

    /// <summary>The packets of one send, in order; each is followed by <see cref="PacketDelayMs"/>.</summary>
    public static List<byte[]> Packets(IReadOnlyList<SlotPayload> slots)
    {
        if (slots.Count > BadgeProject.SlotCount)
            throw new ArgumentException($"The badge holds {BadgeProject.SlotCount} messages.", nameof(slots));

        var packets = new List<byte[]> { new byte[] { 0x00 } };
        var store = new List<byte[]>();
        var index = new Dictionary<string, int>();

        for (int s = 0; s < slots.Count; s++)
        {
            var slot = slots[s];
            var text = new List<byte>();
            foreach (var tile in Tiles(slot.Bitmap))
            {
                var key = Convert.ToHexString(tile);
                if (!index.TryGetValue(key, out int at))
                {
                    at = store.Count;
                    index[key] = at;
                    store.Add(tile);
                }
                // 0x8000 + tile number, big-endian: a reference to a stored picture tile.
                text.Add((byte)(0x80 | (at >> 8)));
                text.Add((byte)at);
            }
            if (text.Count > TextBytes)
                throw new ArgumentException("A message is too long for the badge.", nameof(slots));
            if (store.Count > MaxStoredTiles)
                throw new ArgumentException("The messages hold more picture than the badge can store.", nameof(slots));

            packets.AddRange(MessagePackets(s + 1, SpeedCode(slot.Speed), EffectCode(slot.Mode, slot.Flash), [.. text]));
        }

        packets.AddRange(TilePackets(store));

        int mask = slots.Count == 0 ? 0 : (1 << slots.Count) - 1;
        if (mask != 0) packets.Add([0x02, 0x33, (byte)mask]);
        return packets;
    }

    /// <summary>One message: four packets, header and 60 bytes first, then 3 x 64.</summary>
    public static IEnumerable<byte[]> MessagePackets(int slotNumber, byte speed, byte effect, byte[] text)
    {
        var body = new byte[TextBytes];
        text.AsSpan(0, Math.Min(text.Length, TextBytes)).CopyTo(body);
        byte[] low = [0x00, 0x40, 0x80, 0xC0];
        for (int i = 0; i < 4; i++)
        {
            var data = new List<byte>(64);
            if (i == 0)
            {
                data.AddRange([speed, 0x31, effect, (byte)Math.Min(text.Length, 255)]);
                data.AddRange(body[..60]);
            }
            else
            {
                int offset = 60 + 64 * (i - 1);
                data.AddRange(body[offset..(offset + 64)]);
            }
            yield return Packet(0x06 + slotNumber - 1, low[i], data);
        }
    }

    private static IEnumerable<byte[]> TilePackets(List<byte[]> tiles)
    {
        if (tiles.Count == 0) yield break;
        var blob = tiles.SelectMany(t => t).ToList();
        while (blob.Count % 64 != 0) blob.Add(0);
        for (int i = 0; i < blob.Count; i += 64)
        {
            int address = TileBase + i;
            yield return Packet(address >> 8, (byte)address, blob.GetRange(i, 64));
        }
    }

    private static byte[] Packet(int high, byte low, List<byte> data)
    {
        var packet = new List<byte>(4 + data.Count + 1) { 0x02, 0x31, (byte)high, low };
        packet.AddRange(data);
        int sum = 0;
        for (int i = 1; i < packet.Count; i++) sum += packet[i];
        packet.Add((byte)sum);
        return [.. packet];
    }

    /// <summary>How long <see cref="Run"/> takes: its pauses, and the bytes at the badge's speed (ten bits each).</summary>
    public static TimeSpan Duration(IReadOnlyList<SlotPayload> slots)
    {
        var packets = Packets(slots);
        return TimeSpan.FromMilliseconds((packets.Count - 1) * PacketDelayMs + packets.Sum(p => p.Length) * 10_000.0 / BaudRate);
    }

    /// <summary>
    /// Plays the packets through <paramref name="write"/> with the badge's pacing. <paramref name="cancel"/> only
    /// counts before the first one: the packet that shows the messages goes last.
    /// </summary>
    public static void Run(IReadOnlyList<SlotPayload> slots, Action<byte[]> write, IProgress<double>? progress, CancellationToken cancel)
    {
        var packets = Packets(slots);
        cancel.ThrowIfCancellationRequested();
        for (int i = 0; i < packets.Count; i++)
        {
            write(packets[i]);
            progress?.Report((i + 1) / (double)packets.Count);
            if (i < packets.Count - 1) Thread.Sleep(PacketDelayMs);
        }
    }
}
