using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using SequenceRunner.Models;
using SequenceRunner.Native;

namespace SequenceRunner.Services;

/// <summary>Where a captured picture was found on screen.</summary>
public sealed class TemplateMatch
{
    public TemplateMatch(int x, int y, int width, int height, double similarity)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
        Similarity = similarity;
    }

    public int X { get; }

    public int Y { get; }

    public int Width { get; }

    public int Height { get; }

    /// <summary>How alike the pixels were, 0 to 1.</summary>
    public double Similarity { get; }

    public int CenterX => X + (Width / 2);

    public int CenterY => Y + (Height / 2);

    public string Describe()
    {
        return Win32Input.DescribePosition(CenterX, CenterY) + " (" + (Similarity * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "% alike)";
    }
}

/// <summary>
/// Screenshot matching for the "click a button you can see" action: the picture is a base64 PNG of the area
/// the user drew, and it is looked for on the whole virtual screen by comparing grey values.
/// </summary>
public static class ImageTemplate
{
    /// <summary>How long to wait between looks while the picture is not on screen yet.</summary>
    private const int RetryPauseMilliseconds = 350;

    /// <summary>Captures a rectangle of the screen as a base64 PNG.</summary>
    public static string Capture(ScreenRegion region)
    {
        using Bitmap bitmap = CaptureBitmap(region);
        using MemoryStream stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return Convert.ToBase64String(stream.ToArray());
    }

    /// <summary>
    /// Looks for the picture once. Returns null when it is not on screen; an empty picture is reported by
    /// the caller before this point.
    /// </summary>
    public static TemplateMatch? Locate(string base64Image, double threshold)
    {
        if (string.IsNullOrWhiteSpace(base64Image))
        {
            return null;
        }
        int templateWidth;
        int templateHeight;
        byte[] template = ToGray(Decode(base64Image), out templateWidth, out templateHeight);
        if (templateWidth < 4 || templateHeight < 4)
        {
            return null;
        }

        int screenLeft = Win32Input.GetSystemMetrics(Win32Input.VirtualScreenLeft);
        int screenTop = Win32Input.GetSystemMetrics(Win32Input.VirtualScreenTop);
        int screenWidth = Math.Max(1, Win32Input.GetSystemMetrics(Win32Input.VirtualScreenWidth));
        int screenHeight = Math.Max(1, Win32Input.GetSystemMetrics(Win32Input.VirtualScreenHeight));
        ScreenRegion screen = new ScreenRegion
        {
            X = screenLeft,
            Y = screenTop,
            Width = screenWidth,
            Height = screenHeight,
        };

        int width;
        int height;
        byte[] pixels = ToGray(CaptureBitmap(screen), out width, out height);
        if (width < templateWidth || height < templateHeight)
        {
            return null;
        }

        // Coarse pass: every second or third pixel of both pictures. A full-resolution pass over a 4K screen
        // with a 120x40 button would be billions of comparisons; this is a few million.
        int stride = width > 1600 || height > 1000 ? 3 : 2;
        List<int> candidatesX = new List<int>();
        List<int> candidatesY = new List<int>();
        double bestCoarse = Math.Max(0, Seed(pixels, width, height, template, templateWidth, templateHeight) - 0.1);
        for (int y = 0; y + templateHeight <= height; y += stride)
        {
            for (int x = 0; x + templateWidth <= width; x += stride)
            {
                double score = Compare(pixels, width, x, y, template, templateWidth, templateHeight, stride, (1 - bestCoarse) * 255);
                if (score > bestCoarse)
                {
                    bestCoarse = score;
                }
                if (score >= threshold - 0.1 && candidatesX.Count < 48)
                {
                    candidatesX.Add(x);
                    candidatesY.Add(y);
                }
            }
        }
        if (candidatesX.Count == 0)
        {
            return null;
        }

        // Refine: full-resolution comparison in a small window around each coarse hit.
        double best = 0;
        int bestX = -1;
        int bestY = -1;
        for (int index = 0; index < candidatesX.Count; index++)
        {
            int startX = Math.Max(0, candidatesX[index] - stride);
            int startY = Math.Max(0, candidatesY[index] - stride);
            int endX = Math.Min(width - templateWidth, candidatesX[index] + stride);
            int endY = Math.Min(height - templateHeight, candidatesY[index] + stride);
            for (int y = startY; y <= endY; y++)
            {
                for (int x = startX; x <= endX; x++)
                {
                    double score = Compare(pixels, width, x, y, template, templateWidth, templateHeight, 1, (1 - best) * 255);
                    if (score > best)
                    {
                        best = score;
                        bestX = x;
                        bestY = y;
                    }
                }
            }
        }
        if (bestX < 0 || best < threshold)
        {
            return null;
        }
        return new TemplateMatch(screenLeft + bestX, screenTop + bestY, templateWidth, templateHeight, best);
    }

    /// <summary>Keeps looking until the picture shows up or the time is up.</summary>
    public static async Task<TemplateMatch?> LocateAsync(string base64Image, double threshold, double seconds, CancellationToken token)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(Math.Max(0.5, seconds));
        while (true)
        {
            TemplateMatch? match = Locate(base64Image, threshold);
            if (match is not null)
            {
                return match;
            }
            if (DateTime.UtcNow >= deadline)
            {
                return null;
            }
            await Task.Delay(RetryPauseMilliseconds, token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Similarity of the template at a position: 1 means identical, 0 means as different as possible. The
    /// comparison stops as soon as it cannot beat <paramref name="allowedDifference"/>, which is what makes a
    /// full-screen search affordable.
    /// </summary>
    private static double Compare(byte[] screen, int screenWidth, int originX, int originY, byte[] template, int templateWidth, int templateHeight, int step, double allowedDifference)
    {
        long difference = 0;
        int samples = 0;
        for (int y = 0; y < templateHeight; y += step)
        {
            int screenRow = ((originY + y) * screenWidth) + originX;
            int templateRow = y * templateWidth;
            for (int x = 0; x < templateWidth; x += step)
            {
                int pixel = screen[screenRow + x] - template[templateRow + x];
                difference += pixel < 0 ? -pixel : pixel;
                samples++;
            }
            if (samples > 0 && difference > (long)(allowedDifference * samples))
            {
                return -1;
            }
        }
        if (samples == 0)
        {
            return 0;
        }
        return 1.0 - (difference / (255.0 * samples));
    }

    /// <summary>
    /// A very sparse first look that gives the coarse pass a score to beat, so its early exit starts working
    /// from the first candidate instead of after the whole screen has been compared.
    /// </summary>
    private static double Seed(byte[] screen, int screenWidth, int screenHeight, byte[] template, int templateWidth, int templateHeight)
    {
        const int Step = 12;
        double best = 0;
        for (int y = 0; y + templateHeight <= screenHeight; y += Step)
        {
            for (int x = 0; x + templateWidth <= screenWidth; x += Step)
            {
                double score = Compare(screen, screenWidth, x, y, template, templateWidth, templateHeight, Step, (1 - best) * 255);
                if (score > best)
                {
                    best = score;
                }
            }
        }
        return best;
    }

    private static Bitmap CaptureBitmap(ScreenRegion region)
    {
        int width = Math.Max(1, region.Width);
        int height = Math.Max(1, region.Height);
        Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        try
        {
            using Graphics graphics = Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(region.X, region.Y, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
            return bitmap;
        }
        catch (Exception)
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static Bitmap Decode(string base64Image)
    {
        byte[] bytes = Convert.FromBase64String(base64Image);
        using MemoryStream stream = new MemoryStream(bytes);
        // The copy owns its pixels, so the stream can be disposed straight away.
        using Bitmap decoded = new Bitmap(stream);
        return new Bitmap(decoded);
    }

    /// <summary>Grey copy of a bitmap, one byte per pixel, ready for the comparisons.</summary>
    private static byte[] ToGray(Bitmap bitmap, out int width, out int height)
    {
        width = bitmap.Width;
        height = bitmap.Height;
        byte[] gray = new byte[width * height];
        BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] row = new byte[data.Stride];
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (y * data.Stride)), row, 0, row.Length);
                int rowStart = y * width;
                for (int x = 0; x < width; x++)
                {
                    int offset = x * 4;
                    // Memory order is blue, green, red, alpha.
                    gray[rowStart + x] = (byte)((row[offset] * 29 + row[offset + 1] * 150 + row[offset + 2] * 77) >> 8);
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return gray;
    }
}
