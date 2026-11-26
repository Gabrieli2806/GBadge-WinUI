using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using Color = System.Drawing.Color;
using FontFamily = System.Drawing.FontFamily;

namespace GBadge.Windows.Services.Rendering;

/// <summary>
/// Turns a <see cref="BadgeMessage"/> into the pixels the badge shows. Text is
/// drawn with the built-in pixel font or with any installed font (through
/// GDI+ with one-bit anti-aliasing, so every pixel is either on or off);
/// <c>:name:</c> tokens and matching emoji become <see cref="BadgeIcons"/>.
/// </summary>
public static class MessageRenderer
{
    /// <summary>Row the text baseline sits on before the user's vertical offset.</summary>
    private const int BaselineRow = 8;

    private static readonly object GdiGate = new();

    public static BadgeBitmap Render(BadgeMessage message)
    {
        if (message.Kind == ContentKind.Drawing)
            return BadgeBitmap.FromBase64(message.Drawing);

        var bitmap = RenderText(message.Text, message.Font, message.FontSize, message.Bold,
            message.LetterSpacing, message.VerticalOffset);

        if (message.Invert && bitmap.Width > 0)
        {
            // A dark margin of one column would read as part of the letters once inverted.
            var padded = BadgeBitmap.Concat([new BadgeBitmap(1), bitmap, new BadgeBitmap(1)], 0);
            padded.Invert();
            bitmap = padded;
        }
        return bitmap;
    }

    public static BadgeBitmap RenderText(string text, string font, int size, bool bold, int spacing, int verticalOffset)
    {
        if (string.IsNullOrEmpty(text)) return new BadgeBitmap(0);
        bool builtIn = string.IsNullOrEmpty(font) || font == BadgeMessage.BuiltInFont;

        var parts = new List<BadgeBitmap>();
        var run = new System.Text.StringBuilder();

        void FlushRun()
        {
            if (run.Length == 0) return;
            if (builtIn)
            {
                foreach (var rune in run.ToString().EnumerateRunes())
                {
                    var glyph = PixelFont.Glyph(rune.Value);
                    parts.Add(bold ? Embolden(glyph) : glyph);
                }
            }
            else
            {
                var drawn = RenderSystemRun(run.ToString(), font, size, bold, verticalOffset);
                if (drawn.Width > 0) parts.Add(drawn);
            }
            run.Clear();
        }

        int index = 0;
        while (index < text.Length)
        {
            // :name: tokens first; an unknown name stays as typed.
            if (text[index] == ':')
            {
                int end = text.IndexOf(':', index + 1);
                if (end > index + 1 && end - index <= 12 && BadgeIcons.Find(text[(index + 1)..end]) is { } named)
                {
                    FlushRun();
                    parts.Add(named.Bitmap);
                    index = end + 1;
                    continue;
                }
            }

            var element = StringInfo.GetNextTextElement(text, index);
            var icon = BadgeIcons.FindAlias(element) ?? BadgeIcons.FindAlias(element.Replace("️", ""));
            if (icon is not null)
            {
                FlushRun();
                parts.Add(icon.Bitmap);
            }
            else if (element is "\r" or "\n" or "\r\n" or "\t")
            {
                run.Append(' ');
            }
            else
            {
                run.Append(element);
            }
            index += element.Length;
        }
        FlushRun();

        var result = BadgeBitmap.Concat(parts, spacing);
        if (builtIn && verticalOffset != 0) result.Shift(0, verticalOffset);
        return result;
    }

    /// <summary>Doubles every vertical stroke, the classic way to bold a pixel font.</summary>
    private static BadgeBitmap Embolden(BadgeBitmap glyph)
    {
        if (glyph.IsBlank) return glyph;
        var bold = new BadgeBitmap(glyph.Width + 1);
        for (int x = 0; x < bold.Width; x++)
            bold.SetColumn(x, (ushort)(glyph.Column(x) | glyph.Column(x - 1)));
        return bold;
    }

    // ------------------------------------------------------------ installed fonts

    private static BadgeBitmap RenderSystemRun(string text, string familyName, int size, bool bold, int verticalOffset)
    {
        int leading = text.Length - text.TrimStart(' ').Length;
        int trailing = text.Length - text.TrimEnd(' ').Length;
        var core = text.Trim(' ');
        int spaceWidth = Math.Max(2, size / 3);
        if (core.Length == 0) return new BadgeBitmap(spaceWidth * text.Length);

        BadgeBitmap ink;
        lock (GdiGate)
        {
            ink = DrawWithGdi(core, familyName, size, bold, verticalOffset);
        }

        if (leading == 0 && trailing == 0) return ink;
        return BadgeBitmap.Concat([new BadgeBitmap(leading * spaceWidth), ink, new BadgeBitmap(trailing * spaceWidth)], 0);
    }

    private static BadgeBitmap DrawWithGdi(string text, string familyName, int size, bool bold, int verticalOffset)
    {
        FontFamily family;
        try { family = new FontFamily(familyName); }
        catch (ArgumentException) { family = new FontFamily("Segoe UI"); }

        using (family)
        {
            var style = bold ? FontStyle.Bold : FontStyle.Regular;
            if (!family.IsStyleAvailable(style))
                style = family.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold;

            using var font = new Font(family, size, style, GraphicsUnit.Pixel);
            using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
            format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;

            SizeF measured;
            using (var probe = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(probe))
            {
                g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
                measured = g.MeasureString(text, font, PointF.Empty, format);
            }

            const int margin = 4;
            int width = Math.Clamp((int)Math.Ceiling(measured.Width) + margin * 2, 1, 4000);
            int height = (int)Math.Ceiling(size * 2.0) + margin * 2;
            int sourceBaseline = MeasureBaseline(font, format, margin, height)
                ?? margin + (int)Math.Round(size * family.GetCellAscent(style) / (double)family.GetEmHeight(style));

            using var canvas = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(canvas))
            {
                g.Clear(Color.Black);
                g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
                g.DrawString(text, font, Brushes.White, margin, margin, format);
            }

            var result = new BadgeBitmap(width);
            var data = canvas.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[width * 4];
                int targetBaseline = BaselineRow + verticalOffset;
                for (int y = 0; y < BadgeBitmap.Rows; y++)
                {
                    int sy = y - targetBaseline + sourceBaseline;
                    if ((uint)sy >= (uint)height) continue;
                    Marshal.Copy(data.Scan0 + sy * data.Stride, row, 0, row.Length);
                    for (int x = 0; x < width; x++)
                        if (row[x * 4 + 1] > 127) result[x, y] = true;
                }
            }
            finally
            {
                canvas.UnlockBits(data);
            }
            return result.Trimmed();
        }
    }

    private static readonly Dictionary<(string, float, FontStyle), int?> Baselines = [];

    /// <summary>
    /// The last row a capital H inks, drawn exactly as the text will be. The
    /// font metrics alone put the baseline a row or two off once GDI+ grid-fits
    /// small sizes, which left text sitting too low on the badge.
    /// </summary>
    private static int? MeasureBaseline(Font font, StringFormat format, int margin, int height)
    {
        var key = (font.FontFamily.Name, font.Size, font.Style);
        if (Baselines.TryGetValue(key, out var known)) return known;

        int? baseline = null;
        int width = (int)Math.Ceiling(font.Size * 2) + margin * 2;
        using var canvas = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.Black);
            g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
            g.DrawString("H", font, Brushes.White, margin, margin, format);
        }
        var data = canvas.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[width * 4];
            for (int y = height - 1; y >= 0 && baseline is null; y--)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                for (int x = 0; x < width; x++)
                {
                    if (row[x * 4 + 1] > 127)
                    {
                        baseline = y;
                        break;
                    }
                }
            }
        }
        finally
        {
            canvas.UnlockBits(data);
        }
        Baselines[key] = baseline;
        return baseline;
    }

    /// <summary>Installed font families, for the font picker.</summary>
    public static IReadOnlyList<string> InstalledFonts()
    {
        lock (GdiGate)
        {
            using var fonts = new InstalledFontCollection();
            return fonts.Families.Select(f => f.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
        }
    }
}
