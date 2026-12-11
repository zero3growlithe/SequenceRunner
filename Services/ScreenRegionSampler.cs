using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SequenceRunner.Models;

namespace SequenceRunner.Services;

/// <summary>
/// Grabs the configured screen rectangle and reports how many of its pixels changed since the previous grab.
/// The first grab only stores the baseline; every later one compares against it and then becomes the baseline,
/// so a trigger that fired does not fire again on the same change.
/// </summary>
public sealed class ScreenRegionSampler : IDisposable
{
    private readonly ScreenRegion region;

    private readonly double tolerance;

    private byte[]? previous;

    public ScreenRegionSampler(ScreenRegion region, double pixelTolerance)
    {
        this.region = region;
        tolerance = Math.Clamp(pixelTolerance, 0, 255);
    }

    /// <summary>Percentage of pixels that differ from the previous grab; 0 for the very first grab.</summary>
    public double Capture(out string error)
    {
        error = string.Empty;
        int width = Math.Max(0, region.Width);
        int height = Math.Max(0, region.Height);
        if (width == 0 || height == 0)
        {
            error = "The screen region has no area.";
            return 0;
        }

        try
        {
            using Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(region.X, region.Y, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
            }

            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            double changedPercent;
            try
            {
                int length = data.Stride * height;
                byte[] current = new byte[length];
                Marshal.Copy(data.Scan0, current, 0, length);
                changedPercent = Compare(current, width, height, tolerance);
                previous = current;
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
            return changedPercent;
        }
        catch (Exception exception)
        {
            error = "The screen region could not be read: " + exception.Message;
            return 0;
        }
    }

    private double Compare(byte[] current, int width, int height, double pixelTolerance)
    {
        if (previous is null || previous.Length != current.Length)
        {
            return 0;
        }
        int changed = 0;
        for (int index = 0; index + 3 < current.Length; index += 4)
        {
            if (Math.Abs(current[index] - previous[index]) > pixelTolerance
                || Math.Abs(current[index + 1] - previous[index + 1]) > pixelTolerance
                || Math.Abs(current[index + 2] - previous[index + 2]) > pixelTolerance)
            {
                changed++;
            }
        }
        double pixels = Math.Max(1, width * height);
        return changed * 100.0 / pixels;
    }

    /// <summary>Drops the stored baseline, so the next grab starts over.</summary>
    public void Reset()
    {
        previous = null;
    }

    public void Dispose()
    {
        previous = null;
    }
}
