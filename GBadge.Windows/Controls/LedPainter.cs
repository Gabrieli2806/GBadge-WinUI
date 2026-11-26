using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace GBadge.Windows.Controls;

/// <summary>
/// Draws LED dots into a BGRA buffer for a <see cref="WriteableBitmap"/>.
/// Each dot is copied from one of two pre-rendered sprites (lit, dark), so a
/// frame is a few hundred row copies and no per-pixel maths, and only the dots
/// that changed since the last frame are touched.
/// </summary>
public sealed class LedPainter
{
    public static readonly Color PanelColor = Color.FromArgb(255, 0x0E, 0x0E, 0x11);

    private readonly int _cell;
    private readonly byte[] _on;
    private readonly byte[] _off;
    private ushort[] _drawn;

    public LedPainter(int columns, int cellPixels, Color led)
    {
        Columns = Math.Max(1, columns);
        _cell = Math.Max(2, cellPixels);
        PixelWidth = Columns * _cell;
        PixelHeight = BadgeBitmap.Rows * _cell;
        Pixels = new byte[PixelWidth * PixelHeight * 4];
        _on = Sprite(_cell, led, lit: true);
        _off = Sprite(_cell, led, lit: false);
        _drawn = new ushort[Columns];
        for (int x = 0; x < Columns; x++) DrawColumn(x, 0, force: true);
    }

    public int Columns { get; }
    public int PixelWidth { get; }
    public int PixelHeight { get; }
    public byte[] Pixels { get; }

    /// <summary>Paints the columns; returns false when nothing changed.</summary>
    public bool Paint(ReadOnlySpan<ushort> columns)
    {
        bool changed = false;
        for (int x = 0; x < Columns; x++)
        {
            ushort bits = x < columns.Length ? columns[x] : (ushort)0;
            if (bits == _drawn[x]) continue;
            DrawColumn(x, bits);
            changed = true;
        }
        return changed;
    }

    public WriteableBitmap CreateBitmap()
    {
        var bitmap = new WriteableBitmap(PixelWidth, PixelHeight);
        CopyTo(bitmap);
        return bitmap;
    }

    public void CopyTo(WriteableBitmap bitmap)
    {
        Pixels.CopyTo(bitmap.PixelBuffer);
        bitmap.Invalidate();
    }

    private void DrawColumn(int x, ushort bits, bool force = false)
    {
        int rowBytes = _cell * 4;
        int stride = PixelWidth * 4;
        int changed = force ? BadgeBitmap.ColumnMask : bits ^ _drawn[x];
        for (int y = 0; y < BadgeBitmap.Rows; y++)
        {
            if ((changed & (1 << y)) == 0) continue;
            bool lit = (bits & (1 << y)) != 0;
            var sprite = lit ? _on : _off;
            int origin = (y * _cell) * stride + x * rowBytes;
            for (int py = 0; py < _cell; py++)
                Buffer.BlockCopy(sprite, py * rowBytes, Pixels, origin + py * stride, rowBytes);
        }
        _drawn[x] = bits;
    }

    /// <summary>One opaque, premultiplied BGRA dot on the panel colour.</summary>
    private static byte[] Sprite(int cell, Color led, bool lit)
    {
        var pixels = new byte[cell * cell * 4];
        double center = cell / 2.0;
        double radius = cell * (lit ? 0.38 : 0.34);
        double glow = cell * 0.5;

        // Dark dots: a faint tint of the LED colour over grey, like an unlit diode behind its lens.
        Color dark = Mix(Color.FromArgb(255, 0x26, 0x26, 0x2C), led, 0.10);
        Color core = Mix(led, Color.FromArgb(255, 255, 255, 255), 0.18);

        for (int py = 0; py < cell; py++)
        {
            for (int px = 0; px < cell; px++)
            {
                double dx = px + 0.5 - center, dy = py + 0.5 - center;
                double d = Math.Sqrt(dx * dx + dy * dy);
                Color c = PanelColor;
                if (lit && d < glow)
                {
                    // Soft halo outside the dot, so lit text reads as light rather than paint.
                    double halo = Math.Clamp((glow - d) / (glow - radius), 0, 1);
                    c = Mix(c, led, 0.35 * halo * halo);
                }
                double edge = Math.Clamp(radius - d + 0.5, 0, 1);
                if (edge > 0)
                {
                    var dot = lit ? Mix(led, core, Math.Clamp(1 - d / radius, 0, 1) * 0.8) : dark;
                    c = Mix(c, dot, edge);
                }
                int i = (py * cell + px) * 4;
                pixels[i] = c.B;
                pixels[i + 1] = c.G;
                pixels[i + 2] = c.R;
                pixels[i + 3] = 255;
            }
        }
        return pixels;
    }

    private static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(255,
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    public static Color ParseColor(string? hex)
    {
        if (!string.IsNullOrEmpty(hex))
        {
            var s = hex.TrimStart('#');
            if (s.Length == 6 && uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out var v))
                return Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }
        return Color.FromArgb(255, 0xFF, 0x3B, 0x30);
    }

    /// <summary>A small static picture of the first columns of a message, for lists.</summary>
    public static WriteableBitmap Thumbnail(BadgeBitmap bitmap, Color led, int columns = 44, int cell = 4)
    {
        var painter = new LedPainter(columns, cell, led);
        painter.Paint(bitmap.Columns);
        return painter.CreateBitmap();
    }
}
