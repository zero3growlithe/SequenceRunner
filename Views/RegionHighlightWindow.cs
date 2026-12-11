using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using SequenceRunner.Models;
using SequenceRunner.Native;

namespace SequenceRunner.Views;

/// <summary>
/// Draws the outline of a region over everything for a couple of seconds, so the rectangle in the editor can be
/// checked against the real screen. It lets the mouse through and closes itself.
/// </summary>
public sealed class RegionHighlightWindow : Window
{
    private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };

    private RegionHighlightWindow(ScreenRegion region, double scaleX, double scaleY, int virtualLeft, int virtualTop)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;

        Rectangle outline = new Rectangle
        {
            Stroke = new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30)),
            StrokeThickness = 3,
            Width = region.Width / Math.Max(0.1, scaleX),
            Height = region.Height / Math.Max(0.1, scaleY),
        };
        Canvas canvas = new Canvas();
        canvas.Children.Add(outline);
        Canvas.SetLeft(outline, (region.X - virtualLeft) / Math.Max(0.1, scaleX));
        Canvas.SetTop(outline, (region.Y - virtualTop) / Math.Max(0.1, scaleY));
        Content = canvas;

        SourceInitialized += (_, _) =>
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            Win32Input.PlaceOnVirtualScreen(handle);
            Win32Input.MakeClickThrough(handle);
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Close();
        };
        Loaded += (_, _) => timer.Start();
    }

    /// <summary>Flashes a region outline on the screen; does nothing when the region is empty.</summary>
    public static void Flash(Window owner, ScreenRegion region)
    {
        if (region.Width < 2 || region.Height < 2)
        {
            return;
        }
        DpiScale dpi = VisualTreeHelper.GetDpi(owner);
        RegionHighlightWindow window = new RegionHighlightWindow(
            region,
            dpi.DpiScaleX <= 0 ? 1 : dpi.DpiScaleX,
            dpi.DpiScaleY <= 0 ? 1 : dpi.DpiScaleY,
            Win32Input.GetSystemMetrics(Win32Input.VirtualScreenLeft),
            Win32Input.GetSystemMetrics(Win32Input.VirtualScreenTop));
        window.Show();
    }
}
