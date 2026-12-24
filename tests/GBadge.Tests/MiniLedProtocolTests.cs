namespace GBadge.Tests;

/// <summary>Pins <see cref="MiniLedProtocol"/> to what Device::MiniLED sends, which is what the tested badge accepted.</summary>
public class MiniLedProtocolTests
{
    private static SlotPayload Slot(BadgeBitmap bitmap, BadgeMode mode = BadgeMode.ScrollLeft, int speed = 8, bool flash = false) =>
        new(bitmap, mode, speed, flash, false);

    private static byte Sum(byte[] packet) => (byte)packet.Skip(1).Take(packet.Length - 2).Sum(b => b);

    [Fact]
    public void A_send_is_wake_messages_tiles_then_show()
    {
        var a = new BadgeBitmap(12);
        a[0, 0] = true;
        var packets = MiniLedProtocol.Packets([Slot(a), Slot(new BadgeBitmap(24), BadgeMode.Still, 1)]);

        Assert.Equal([0x00], packets[0]);
        // Two messages of four packets, one 64-byte tile packet (two distinct tiles), the show mask.
        Assert.Equal(1 + 8 + 1 + 1, packets.Count);
        Assert.Equal([0x02, 0x33, 0x03], packets[^1]);

        var first = packets[1];
        Assert.Equal(69, first.Length);
        Assert.Equal([0x02, 0x31, 0x06, 0x00], first[..4]);
        Assert.Equal((byte)'5', first[4]);         // speed 8 of 8 -> badge speed 5
        Assert.Equal(0x31, first[5]);
        Assert.Equal(0x42, first[6]);              // scroll
        Assert.Equal(2, first[7]);                 // one tile = two text bytes
        Assert.Equal([0x80, 0x00], first[8..10]);  // reference to tile 0
        Assert.Equal(Sum(first), first[^1]);

        Assert.Equal([0x02, 0x31, 0x06, 0x40], packets[2][..4]);
        Assert.Equal([0x02, 0x31, 0x06, 0xC0], packets[4][..4]);

        var second = packets[5];
        Assert.Equal([0x02, 0x31, 0x07, 0x00], second[..4]);
        Assert.Equal((byte)'1', second[4]);
        Assert.Equal(0x41, second[6]);             // hold
        Assert.Equal(4, second[7]);
        Assert.Equal([0x80, 0x01, 0x80, 0x01], second[8..12]);    // two blank tiles, stored once

        var tiles = packets[9];
        Assert.Equal([0x02, 0x31, 0x0E, 0x00], tiles[..4]);
        Assert.Equal(0x80, tiles[4]);              // tile 0, row 0, column 0 = high bit
        Assert.Equal(Sum(tiles), tiles[^1]);
    }

    [Fact]
    public void Tiles_are_twelve_rows_of_two_bytes()
    {
        var b = new BadgeBitmap(13);
        b[11, 10] = true;
        b[12, 0] = true;
        var tiles = MiniLedProtocol.Tiles(b);
        Assert.Equal(2, tiles.Count);
        Assert.All(tiles, t => Assert.Equal(24, t.Length));
        Assert.Equal(0x00, tiles[0][20]);
        Assert.Equal(0x10, tiles[0][21]);          // column 11 is bit 4 of the second byte
        Assert.Equal(0x80, tiles[1][0]);
        Assert.Equal(0, tiles[0][22] | tiles[0][23]);    // row 12 stays dark
    }

    [Theory]
    [InlineData(1, '1')] [InlineData(4, '3')] [InlineData(5, '3')] [InlineData(8, '5')]
    public void Speeds_map_onto_five(int speed, char expected) => Assert.Equal((byte)expected, MiniLedProtocol.SpeedCode(speed));

    [Fact]
    public void Effects_and_capacity()
    {
        Assert.Equal(0x45, MiniLedProtocol.EffectCode(BadgeMode.Still, flash: true));
        Assert.Equal(0x43, MiniLedProtocol.EffectCode(BadgeMode.DropDown, flash: false));
        Assert.Equal(0x44, MiniLedProtocol.EffectCode(BadgeMode.ScrollLeft, flash: true));
        Assert.Equal(0x42, MiniLedProtocol.EffectCode(BadgeMode.Laser, flash: false));

        var wide = new BadgeBitmap(12 * 127);
        for (int x = 0; x < wide.Width; x++) wide[x, x % 11] = true;
        Assert.False(MiniLedProtocol.Fits([Slot(wide)]));
        Assert.True(MiniLedProtocol.Fits([Slot(new BadgeBitmap(12 * 126))]));
    }

    private sealed class FakeLine(bool echo) : ISerialLine
    {
        public int Baud;
        public List<byte> Sent = [];
        private byte[] _pending = [];

        public void SetBaudRate(int baudRate) => Baud = baudRate;

        public void Write(byte[] data)
        {
            Sent.AddRange(data);
            if (echo && Baud == MiniLedProtocol.BaudRate) _pending = data;
        }

        public byte[] Read(int timeoutMs)
        {
            var r = _pending;
            _pending = [];
            return r;
        }
    }

    [Fact]
    public void Automatic_sends_to_the_badge_that_answers()
    {
        var used = Pl2303Badge.Send(new FakeLine(echo: true), SerialProtocolChoice.Auto, [Slot(new BadgeBitmap(8))], null, CancellationToken.None);
        Assert.Equal(BadgeFormat.MiniLed, used);
    }

    [Fact]
    public void Automatic_sends_nothing_to_a_badge_that_does_not_answer()
    {
        var quiet = new FakeLine(echo: false);
        Assert.Throws<BadgeNoAnswerException>(() =>
            Pl2303Badge.Send(quiet, SerialProtocolChoice.Auto, [Slot(new BadgeBitmap(8))], null, CancellationToken.None));
        Assert.Equal([0x00], quiet.Sent);     // the question, nothing else
    }

    [Theory]
    [InlineData(SerialProtocolChoice.B1248, BadgeFormat.B1248, SerialBadgeProtocol.BaudRate)]
    [InlineData(SerialProtocolChoice.MiniLed, BadgeFormat.MiniLed, MiniLedProtocol.BaudRate)]
    public void A_chosen_protocol_is_used_without_asking(SerialProtocolChoice choice, BadgeFormat format, int baud)
    {
        var quiet = new FakeLine(echo: false);
        Assert.Equal(format, Pl2303Badge.Send(quiet, choice, [Slot(new BadgeBitmap(8))], null, CancellationToken.None));
        Assert.Equal(baud, quiet.Baud);
        Assert.True(quiet.Sent.Count > 50);       // the messages went out
    }

    [Fact]
    public void The_time_it_announces_is_the_time_it_takes()
    {
        IReadOnlyList<SlotPayload> slots = [Slot(new BadgeBitmap(8))];
        var announced = Pl2303Badge.Duration(SerialProtocolChoice.Auto, slots)!.Value;

        // The pauses are the fixed part; the bytes at 38400 baud are the rest (a line that is not there takes none).
        var pauses = TimeSpan.FromMilliseconds((MiniLedProtocol.Packets(slots).Count - 1) * MiniLedProtocol.PacketDelayMs);
        Assert.InRange(announced - pauses, TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(200));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        MiniLedProtocol.Run(slots, _ => { }, null, CancellationToken.None);
        Assert.InRange(watch.Elapsed, pauses - TimeSpan.FromMilliseconds(50), pauses + TimeSpan.FromSeconds(1));

        Assert.Null(Pl2303Badge.Duration(SerialProtocolChoice.B1248, slots));
    }
}
