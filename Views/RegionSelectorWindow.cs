using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using SequenceRunner.Models;
using SequenceRunner.Native;

namespace SequenceRunner.Views;

/// <summary>
/// A dark sheet over every monitor: drag from the first corner to the opposite one and the rectangle is taken
/// in physical screen pixels. Escape cancels.
/// </summary>
public sealed class RegionSelectorWindow : Window
{
    private readonly Canvas canvas = new Canvas();

    private readonly Rectangle selection = new Rectangle
    {
        Stroke = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)),
        StrokeThickness = 2,
        Fill = new SolidColorBrush(Color.FromArgb(40, 0x3B, 0x82, 0xF6)),
        Visibility = Visibility.Collapsed,
    };

    private readonly TextBlock hint = new TextBlock
    {
        Text = "Drag from the first corner of the region to the opposite one — Escape cancels",
        Foreground = Brushes.White,
        FontSize = 15,
        FontWeight = FontWeights.SemiBold,
    };

    private Point anchor;

    private bool dragging;

    public RegionSelectorWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0));
        Topmost = true;
        ShowInTaskbar = false;
        Cursor = Cursors.Cross;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = canvas;
        canvas.Children.Add(selection);
        canvas.Children.Add(hint);

        SourceInitialized += (_, _) => Win32Input.PlaceOnVirtualScreen(new WindowInteropHelper(this).Handle);
        Loaded += (_, _) =>
        {
            Canvas.SetLeft(hint, (SystemParameters.PrimaryScreenWidth - 520) / 2);
            Canvas.SetTop(hint, 40);
            Activate();
            Focus();
        };
        MouseLeftButtonDown += OnPressed;
        MouseMove += OnMoved;
        MouseLeftButtonUp += OnReleased;
        PreviewKeyDown += OnKeyDown;
    }

    /// <summary>The chosen rectangle in physical screen pixels; null when the sheet was cancelled.</summary>
    public ScreenRegion? Result { get; private set; }

    private void OnPressed(object sender, MouseButtonEventArgs e)
    {
        anchor = e.GetPosition(this);
        dragging = true;
        selection.Visibility = Visibility.Visible;
        UpdateSelection(anchor);
        CaptureMouse();
    }

    private void OnMoved(object sender, MouseEventArgs e)
    {
        if (!dragging)
        {
            return;
        }
        UpdateSelection(e.GetPosition(this));
    }

    private void OnReleased(object sender, MouseButtonEventArgs e)
    {
        if (!dragging)
        {
            return;
        }
        dragging = false;
        ReleaseMouseCapture();
        ScreenRegion region = ToScreenRectangle(anchor, e.GetPosition(this));
        if (region.Width < 2 || region.Height < 2)
        {
            Result = null;
            DialogResult = false;
            return;
        }
        Result = region;
        // ShowDialog only reports true when DialogResult is set; Close alone would look like a cancel.
        DialogResult = true;
    }

    private void UpdateSelection(Point current)
    {
        Canvas.SetLeft(selection, Math.Min(anchor.X, current.X));
        Canvas.SetTop(selection, Math.Min(anchor.Y, current.Y));
        selection.Width = Math.Abs(current.X - anchor.X);
        selection.Height = Math.Abs(current.Y - anchor.Y);
    }

    /// <summary>Window units to physical pixels: the sheet covers the virtual screen exactly.</summary>
    private ScreenRegion ToScreenRectangle(Point first, Point second)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX <= 0 ? 1 : dpi.DpiScaleX;
        double scaleY = dpi.DpiScaleY <= 0 ? 1 : dpi.DpiScaleY;
        int left = Win32Input.GetSystemMetrics(Win32Input.VirtualScreenLeft);
        int top = Win32Input.GetSystemMetrics(Win32Input.VirtualScreenTop);
        double firstX = Math.Min(first.X, second.X);
        double firstY = Math.Min(first.Y, second.Y);
        return new ScreenRegion
        {
            X = left + (int)Math.Round(firstX * scaleX),
            Y = top + (int)Math.Round(firstY * scaleY),
            Width = (int)Math.Round(Math.Abs(second.X - first.X) * scaleX),
            Height = (int)Math.Round(Math.Abs(second.Y - first.Y) * scaleY),
        };
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Result = null;
            DialogResult = false;
        }
    }
}
