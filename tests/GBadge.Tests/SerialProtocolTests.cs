namespace GBadge.Tests;

/// <summary>Pins <see cref="SerialBadgeProtocol"/> to what Dirk Reiners' ledbadge.py sends.</summary>
public class SerialProtocolTests
{
    private static SlotPayload Slot(int width, BadgeMode mode = BadgeMode.ScrollLeft, int speed = 5, bool flash = false, bool border = false) =>
        new(new BadgeBitmap(width), mode, speed, flash, border);

    [Fact]
    public void Header_matches_ledbadge_py()
    {
        // Two messages, 16 and 24 columns: 2 and 3 bytes per row.
        var header = SerialBadgeProtocol.Header(
        [
            Slot(16, BadgeMode.Still, 3, flash: true),
            Slot(24, BadgeMode.ScrollLeft, 8, border: true),
        ]);

        Assert.Equal(42, header.Length);
        Assert.Equal(0x00, header[0]);
        Assert.Equal(0x04 | (2 << 4) | 0x08, header[1]);    // still, speed 3 -> 2, blink
        Assert.Equal(0x00 | (7 << 4) | 0x80, header[2]);    // left, speed 8 -> 7, marquee
        for (int i = 3; i <= 8; i++) Assert.Equal(header[2], header[i]);   // unused slots repeat the last

        Assert.Equal(new byte[] { 0, 8, 0, 0 }, header[9..13]);    // slot 1: prev 0, offset 0
        Assert.Equal(new byte[] { 2, 8, 2, 0 }, header[13..17]);   // slot 2: prev 2, offset 2
        Assert.Equal(new byte[] { 3, 8, 5, 0 }, header[17..21]);   // first unused: prev 3, offset 5
        Assert.Equal(new byte[] { 0, 8, 5, 0 }, header[21..25]);   // then prev 0
        Assert.Equal(0x00, header[41]);
    }

    [Fact]
    public void Rows_are_row_major_across_messages_and_twelve_tall()
    {
        var first = new BadgeBitmap(8);
        first[0, 0] = true;
        var second = new BadgeBitmap(9);
        second[8, 10] = true;
        var rows = SerialBadgeProtocol.Rows([new(first, BadgeMode.Still, 5, false, false), new(second, BadgeMode.Still, 5, false, false)]);

        Assert.Equal(12, rows.Length);
        Assert.All(rows, r => Assert.Equal(3, r.Length));
        Assert.Equal(0x80, rows[0][0]);
        Assert.Equal(0x80, rows[10][2]);    // column 8 of message 2 = byte 2 of the row, high bit
        Assert.All(rows[11], b => Assert.Equal(0, b));
    }

    [Fact]
    public void Script_greets_then_header_then_paced_rows()
    {
        var script = SerialBadgeProtocol.Script([Slot(44 * 8)]).ToList();     // 44 bytes per row
        Assert.Equal("Hello"u8.ToArray(), script[0].Bytes);
        Assert.Equal(50, script[0].PauseMs);
        Assert.Equal(42, script[1].Bytes.Length);
        Assert.Equal(500, script[1].PauseMs);

        var pixels = script.Skip(2).ToList();
        Assert.Equal(12 * 44, pixels.Sum(p => p.Bytes.Length));
        // 5 rows = 220 bytes; the 6th row crosses 256 and is split there with a 500 ms pause.
        Assert.Equal(36, pixels[5].Bytes.Length);
        Assert.Equal(500, pixels[5].PauseMs);
        Assert.Equal(8, pixels[6].Bytes.Length);
        Assert.Equal(90, pixels[6].PauseMs);
    }

    [Fact]
    public void Laser_is_sent_as_still_and_width_is_limited()
    {
        Assert.Equal(4, SerialBadgeProtocol.EffectCode(BadgeMode.Laser));
        Assert.Equal(7, SerialBadgeProtocol.EffectCode(BadgeMode.Curtain));
        Assert.False(SerialBadgeProtocol.Supports(BadgeMode.Laser));
        Assert.Throws<ArgumentException>(() => SerialBadgeProtocol.Header([Slot(256 * 8)]));
    }
}
