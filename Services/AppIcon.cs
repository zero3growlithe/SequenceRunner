using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace SequenceRunner.Services;

/// <summary>
/// Draws the notification-area and window icon at run time, so the repository needs no binary asset and the
/// icon can never be missing from a published folder.
/// </summary>
internal static class AppIcon
{
    /// <summary>A new icon instance every call; the caller owns it.</summary>
    public static Icon Create(int size)
    {
        using Bitmap bitmap = new Bitmap(size, size);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);
            using SolidBrush background = new SolidBrush(Color.FromArgb(0x2B, 0x33, 0x42));
            graphics.FillEllipse(background, 0, 0, size - 1, size - 1);
            using SolidBrush accent = new SolidBrush(Color.FromArgb(0x4C, 0x9A, 0xFF));
            float triangle = size * 0.34f;
            float left = size * 0.36f;
            float top = size * 0.28f;
            graphics.FillPolygon(accent, new[]
            {
                new PointF(left, top),
                new PointF(left, top + triangle),
                new PointF(left + triangle * 0.9f, top + triangle / 2),
            });
        }
        IntPtr handle = bitmap.GetHicon();
        try
        {
            using Icon temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);
}
