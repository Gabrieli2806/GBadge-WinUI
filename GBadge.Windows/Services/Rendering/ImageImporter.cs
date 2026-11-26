using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Color = System.Drawing.Color;
using Image = System.Drawing.Image;

namespace GBadge.Windows.Services.Rendering;

public sealed record ImportOptions(int Threshold = 128, bool Invert = false, bool Dither = false, int MaxWidth = 400);

/// <summary>
/// Turns a picture file into badge pixels: scaled to the badge's 11 rows,
/// grey-scaled, then cut at a threshold or dithered. An animated GIF becomes
/// one 48-column frame per GIF frame, ready for animation mode.
/// </summary>
public static class ImageImporter
{
    public static IReadOnlyList<BadgeBitmap> Load(string path, ImportOptions options)
    {
        using var image = Image.FromFile(path);
        var frames = new List<BadgeBitmap>();

        int frameCount = 1;
        try
        {
            if (image.FrameDimensionsList.Contains(FrameDimension.Time.Guid))
                frameCount = image.GetFrameCount(FrameDimension.Time);
        }
        catch (ExternalException)
        {
        }

        if (frameCount <= 1)
        {
            frames.Add(Convert(image, options, fitWidth: options.MaxWidth));
            return frames;
        }

        // The badge memory holds about 700 columns of 8; 60 frames is already a lot.
        frameCount = Math.Min(frameCount, 60);
        for (int i = 0; i < frameCount; i++)
        {
            image.SelectActiveFrame(FrameDimension.Time, i);
            var frame = Convert(image, options, fitWidth: 44);
            var padded = new BadgeBitmap(BadgeMessage.AnimationFrameWidth);
            int at = (BadgeMessage.AnimationFrameWidth - frame.Width) / 2;
            for (int x = 0; x < frame.Width; x++) padded.SetColumn(at + x, frame.Column(x));
            frames.Add(padded);
        }
        return frames;
    }

    private static BadgeBitmap Convert(Image source, ImportOptions options, int fitWidth)
    {
        double scale = Math.Min(BadgeBitmap.Rows / (double)source.Height, fitWidth / (double)source.Width);
        int width = Math.Max(1, (int)Math.Round(source.Width * scale));
        int height = Math.Max(1, Math.Min(BadgeBitmap.Rows, (int)Math.Round(source.Height * scale)));

        using var small = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(source, new Rectangle(0, 0, width, height));
        }

        // Luminance, with transparent pixels counted as dark.
        var grey = new float[width * height];
        var data = small.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[width * 4];
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                for (int x = 0; x < width; x++)
                {
                    float b = row[x * 4], gr = row[x * 4 + 1], r = row[x * 4 + 2], a = row[x * 4 + 3] / 255f;
                    float l = (0.2126f * r + 0.7152f * gr + 0.0722f * b) * a;
                    grey[y * width + x] = options.Invert ? 255 - l : l;
                }
            }
        }
        finally
        {
            small.UnlockBits(data);
        }

        var result = new BadgeBitmap(width);
        int top = (BadgeBitmap.Rows - height) / 2;
        float threshold = Math.Clamp(options.Threshold, 1, 254);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                float value = grey[i];
                bool on = value >= threshold;
                if (on) result[x, top + y] = true;
                if (!options.Dither) continue;

                // Floyd–Steinberg: push the rounding error onto unvisited neighbours.
                float error = value - (on ? 255 : 0);
                if (x + 1 < width) grey[i + 1] += error * 7 / 16;
                if (y + 1 < height)
                {
                    if (x > 0) grey[i + width - 1] += error * 3 / 16;
                    grey[i + width] += error * 5 / 16;
                    if (x + 1 < width) grey[i + width + 1] += error * 1 / 16;
                }
            }
        }
        return result;
    }
}
