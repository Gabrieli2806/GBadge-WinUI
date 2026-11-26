namespace GBadge.Tests;

public class RenderingTests
{
    [Fact]
    public void Every_printable_ascii_character_has_a_glyph_inside_the_badge()
    {
        for (int c = 32; c < 127; c++)
        {
            Assert.True(PixelFont.Has(c), $"missing '{(char)c}'");
            var g = PixelFont.Glyph(c);
            Assert.InRange(g.Width, 1, 6);
        }
    }

    [Theory]
    [InlineData('á')] [InlineData('é')] [InlineData('í')] [InlineData('ó')] [InlineData('ú')]
    [InlineData('ñ')] [InlineData('Ñ')] [InlineData('Á')] [InlineData('ü')] [InlineData('¿')] [InlineData('¡')] [InlineData('ç')]
    public void Spanish_characters_render(char c)
    {
        Assert.True(PixelFont.Has(c));
        var accented = PixelFont.Glyph(c);
        Assert.False(accented.IsBlank);
    }

    [Fact]
    public void Accents_sit_above_the_letter()
    {
        var plain = PixelFont.Glyph('A');
        var acute = PixelFont.Glyph('Á');
        bool topRowsEmpty = true;
        for (int x = 0; x < plain.Width; x++) topRowsEmpty &= (plain.Column(x) & 0b11) == 0;
        Assert.True(topRowsEmpty);
        Assert.Contains(Enumerable.Range(0, acute.Width), x => (acute.Column(x) & 0b11) != 0);
    }

    [Fact]
    public void Letter_A_is_five_wide_on_rows_two_to_eight()
    {
        var a = MessageRenderer.RenderText("A", BadgeMessage.BuiltInFont, 11, false, 1, 0);
        Assert.Equal(5, a.Width);
        int rows = 0;
        for (int x = 0; x < a.Width; x++) rows |= a.Column(x);
        Assert.Equal(0b0_0111_1111_00, rows);
    }

    [Fact]
    public void Icon_tokens_and_emoji_give_the_same_picture()
    {
        var token = MessageRenderer.RenderText(":heart:", BadgeMessage.BuiltInFont, 11, false, 1, 0);
        var emoji = MessageRenderer.RenderText("♥", BadgeMessage.BuiltInFont, 11, false, 1, 0);
        var emoji2 = MessageRenderer.RenderText("❤️", BadgeMessage.BuiltInFont, 11, false, 1, 0);
        Assert.Equal(BadgeIcons.Find("heart")!.Bitmap.Columns.ToArray(), token.Columns.ToArray());
        Assert.Equal(token.Columns.ToArray(), emoji.Columns.ToArray());
        Assert.Equal(token.Columns.ToArray(), emoji2.Columns.ToArray());

        // An unknown name stays as text.
        var unknown = MessageRenderer.RenderText(":nope:", BadgeMessage.BuiltInFont, 11, false, 1, 0);
        Assert.True(unknown.Width > 10);
    }

    [Fact]
    public void Bold_and_spacing_widen_the_text()
    {
        var normal = MessageRenderer.RenderText("HI", BadgeMessage.BuiltInFont, 11, false, 1, 0);
        var bold = MessageRenderer.RenderText("HI", BadgeMessage.BuiltInFont, 11, true, 1, 0);
        var spaced = MessageRenderer.RenderText("HI", BadgeMessage.BuiltInFont, 11, false, 3, 0);
        Assert.Equal(5 + 1 + 3, normal.Width);
        Assert.Equal(normal.Width + 2, bold.Width);
        Assert.Equal(normal.Width + 2, spaced.Width);
    }

    [Fact]
    public void Installed_fonts_render_within_eleven_rows()
    {
        var text = MessageRenderer.RenderText("Hola", "Arial", 11, false, 1, 0);
        Assert.True(text.Width > 10);
        Assert.False(text.IsBlank);
        foreach (var c in text.Columns) Assert.Equal(0, c & ~BadgeBitmap.ColumnMask);
    }

    [Fact]
    public void Invert_adds_a_lit_margin()
    {
        var m = new BadgeMessage { Text = "I", Invert = true };
        var b = MessageRenderer.Render(m);
        Assert.Equal(3 + 2, b.Width);
        Assert.Equal(BadgeBitmap.ColumnMask, b.Column(0));
    }
}
