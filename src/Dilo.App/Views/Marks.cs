using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Dilo.App.Platform;

namespace Dilo.App.Views;

/// <summary>Numbers over everything that can be clicked, or a grid over a part of the screen. Clicks pass through it.</summary>
internal sealed class Marks : Window
{
    private readonly Canvas _canvas = new();

    public Marks()
    {
        Title = "Dilo numbers";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        IsHitTestVisible = false;
        Content = _canvas;
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            Native.SetWindowLongW(h, Native.GWL_EXSTYLE, Native.GetWindowLongW(h, Native.GWL_EXSTYLE)
                | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT);
        };
    }

    /// <summary>Covers <paramref name="area"/> (screen pixels) and returns pixels → drawing units.</summary>
    private double Cover(Rect area)
    {
        _canvas.Children.Clear();
        if (!IsVisible) Show();
        var h = new WindowInteropHelper(this).Handle;
        // Twice: moving to a screen with another zoom makes Windows resize it.
        for (var i = 0; i < 2; i++)
            Native.SetWindowPos(h, new IntPtr(-1), (int)area.X, (int)area.Y, (int)area.Width, (int)area.Height, 0x0010 /* no activate */);
        return VisualTreeHelper.GetDpi(this).DpiScaleX;
    }

    public void ShowNumbers(IReadOnlyList<Rect> places)
    {
        if (places.Count == 0) { Hide(); return; }
        var screens = System.Windows.Forms.SystemInformation.VirtualScreen;
        var all = places.Aggregate(Rect.Union);
        all.Inflate(30, 20);
        all.Intersect(new Rect(screens.X, screens.Y, screens.Width, screens.Height));
        if (all.IsEmpty) { Hide(); return; }
        var scale = Cover(all);
        for (var i = 0; i < places.Count; i++)
        {
            var label = Label((i + 1).ToString(), 11.5);
            label.Measure(new Size(200, 100));
            // At the thing's top left corner, a little outside it, so its words can still be read.
            Canvas.SetLeft(label, Math.Max(0, (places[i].X - all.X) / scale - label.DesiredSize.Width * 0.45));
            Canvas.SetTop(label, Math.Max(0, (places[i].Y - all.Y) / scale - label.DesiredSize.Height * 0.35));
            _canvas.Children.Add(label);
        }
    }

    public void ShowGrid(Rect area)
    {
        var scale = Cover(area);
        double w = area.Width / scale / 3, h = area.Height / scale / 3;
        for (var i = 0; i < 9; i++)
        {
            var label = Label((i + 1).ToString(), Math.Clamp(h / 4, 9, 20));
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            var cell = new Border { Width = w, Height = h, BorderThickness = new Thickness(0.75), BorderBrush = (Brush)FindResource("Gold"), Child = label };
            Canvas.SetLeft(cell, i % 3 * w);
            Canvas.SetTop(cell, i / 3 * h);
            _canvas.Children.Add(cell);
        }
    }

    private Border Label(string text, double size) => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x0A, 0x0A, 0x0C)), BorderBrush = (Brush)FindResource("Gold"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 0, 4, 1),
        Child = new TextBlock { Text = text, FontFamily = (FontFamily)FindResource("Sans"), FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("GoldLight") },
    };
}
