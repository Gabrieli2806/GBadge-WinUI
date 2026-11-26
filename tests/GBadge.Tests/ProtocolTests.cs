namespace GBadge.Tests;

public class ProtocolTests
{
    private static readonly DateTime Stamp = new(2026, 11, 24, 18, 5, 9);

    [Fact]
    public void Header_matches_the_documented_layout()
    {
        var bitmap = new BadgeBitmap(8);
        bitmap[0, 0] = true;
        var payload = BadgeProtocol.Build([new SlotPayload(bitmap, BadgeMode.Still, 5, Flash: true, Border: true)], 50, Stamp);

        Assert.Equal("wang"u8.ToArray(), payload[..4]);
        Assert.Equal(0x20, payload[5]);         // 50 %
        Assert.Equal(0x01, payload[6]);         // flash on message 1
        Assert.Equal(0x01, payload[7]);         // border on message 1
        Assert.Equal(0x44, payload[8]);         // speed 5 -> nibble 4, mode 4
        Assert.Equal(0x40, payload[9]);         // unused slots keep the firmware default
        Assert.Equal(0x00, payload[16]);
        Assert.Equal(0x01, payload[17]);        // one 8-column group
        Assert.Equal(new byte[] { 26, 11, 24, 18, 5, 9 }, payload[38..44]);
        Assert.Equal(128, payload.Length);      // header + 11 bytes, padded to 64
        Assert.Equal(0x80, payload[64]);        // column 0, row 0 -> high bit of the first byte
    }

    [Theory]
    [InlineData(100, 0x00)]
    [InlineData(75, 0x10)]
    [InlineData(50, 0x20)]
    [InlineData(25, 0x40)]
    public void Brightness_levels(int percent, int expected) => Assert.Equal(expected, BadgeProtocol.BrightnessByte(percent));

    [Fact]
    public void Lengths_are_big_endian_and_messages_are_back_to_back()
    {
        var wide = new BadgeBitmap(300 * 8);
        var small = new BadgeBitmap(3);
        small[2, 10] = true;
        var payload = BadgeProtocol.Build(
        [
            new SlotPayload(wide, BadgeMode.ScrollLeft, 1, false, false),
            new SlotPayload(small, BadgeMode.Laser, 8, false, true),
        ], 100, Stamp);

        Assert.Equal(300 >> 8, payload[16]);
        Assert.Equal(300 & 0xFF, payload[17]);
        Assert.Equal(0, payload[18]);
        Assert.Equal(1, payload[19]);
        Assert.Equal(0x00, payload[8]);         // speed 1, scroll left
        Assert.Equal(0x78, payload[9]);         // speed 8, laser
        Assert.Equal(0x02, payload[7]);         // border on message 2

        int second = 64 + 300 * 11;
        Assert.Equal(0x20, payload[second + 10]);   // column 2, row 10
        Assert.Equal(0, payload.Length % 64);
    }

    [Fact]
    public void Bitmap_bytes_are_rows_of_eight_column_groups()
    {
        var b = new BadgeBitmap(10);
        b[7, 3] = true;
        b[8, 3] = true;
        var bytes = b.ToBadgeBytes();
        Assert.Equal(22, bytes.Length);
        Assert.Equal(0x01, bytes[3]);
        Assert.Equal(0x80, bytes[11 + 3]);
    }

    [Fact]
    public void Composer_skips_empty_slots_and_pads_animation_frames()
    {
        var project = new BadgeProject();
        project.Messages.Add(new BadgeMessage { Text = "   " });
        project.Messages.Add(new BadgeMessage { Text = "Hi", Mode = BadgeMode.Animation });
        project.Normalize();

        var slots = BadgeComposer.Slots(project);
        Assert.Single(slots);
        Assert.Equal(BadgeMessage.AnimationFrameWidth, slots[0].Bitmap.Width);

        var composed = BadgeComposer.Compose(project);
        Assert.Equal(1, composed.MessageCount);
        Assert.Equal(192, composed.WangPayloadBytes);   // 64 header + 66 bytes, padded to a multiple of 64
        Assert.Equal(6, composed.B1248WidthBytes);     // 48 columns = 6 bytes per row
        Assert.True(composed.FitsOn(BadgeFormat.Wang));
        Assert.True(composed.FitsOn(BadgeFormat.B1248));

        var payload = BadgeProtocol.Build(composed.Slots, 100, Stamp);
        Assert.Equal(6, payload[17]);                   // 48 columns = 6 groups, in slot 1
    }

    [Fact]
    public void Base64_round_trip()
    {
        var b = new BadgeBitmap(50);
        for (int x = 0; x < 50; x++) b[x, x % 11] = true;
        var copy = BadgeBitmap.FromBase64(b.ToBase64());
        Assert.Equal(b.Columns.ToArray(), copy.Columns.ToArray());
        Assert.Equal(0, BadgeBitmap.FromBase64("not base64!").Width);
    }

    [Fact]
    public void Normalize_repairs_a_damaged_project()
    {
        var p = new BadgeProject { Brightness = 60, Messages = [new BadgeMessage { Speed = 99, Font = "", Mode = (BadgeMode)42 }] };
        p.Normalize();
        Assert.Equal(BadgeProject.SlotCount, p.Messages.Count);
        Assert.Equal(75, p.Brightness);
        Assert.Equal(8, p.Messages[0].Speed);
        Assert.Equal(BadgeMessage.BuiltInFont, p.Messages[0].Font);
        Assert.Equal(BadgeMode.ScrollLeft, p.Messages[0].Mode);
    }
}
