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

    /// <summary>Covers everything in <paramref name="places"/>, with room for labels; null if none of it is on a screen.</summary>
    private (Rect All, double Scale)? CoverAll(IReadOnlyList<Rect> places)
    {
        var screens = System.Windows.Forms.SystemInformation.VirtualScreen;
        var all = places.Aggregate(Rect.Union);
        all.Inflate(30, 20);
        all.Intersect(new Rect(screens.X, screens.Y, screens.Width, screens.Height));
        if (places.Count == 0 || all.IsEmpty) { _canvas.Children.Clear(); Hide(); return null; }
        return (all, Cover(all));
    }

    /// <param name="within">The area these numbers belong to, outlined faintly so the eye knows where to look.</param>
    public void ShowNumbers(IReadOnlyList<Rect> places, Rect? within = null)
    {
        if (CoverAll(places) is not var (all, scale)) return;
        if (within is { } area) _canvas.Children.Add(Outline(area, all, scale, 0.55, fill: false));
        var taken = new List<Rect>();
        for (var i = 0; i < places.Count; i++)
        {
            var label = Label((i + 1).ToString(), 11.5);
            label.Measure(new Size(200, 100));
            var size = label.DesiredSize;
            // At the thing's top left corner, a little outside it, so its words can still be read.
            var x = Math.Max(0, (places[i].X - all.X) / scale - size.Width * 0.45);
            var y = Math.Max(0, (places[i].Y - all.Y) / scale - size.Height * 0.35);
            // Never one label on top of another: along the thing's top edge, or else its left edge.
            var spot = new Rect(x, y, size.Width, size.Height);
            foreach (var (dx, dy) in new[] { (0.0, 0.0), (size.Width + 1, 0), (0, size.Height + 1), (size.Width + 1, size.Height + 1), (2 * size.Width + 2, 0) })
            {
                var tried = new Rect(x + dx, y + dy, size.Width, size.Height);
                if (taken.Any(t => t.IntersectsWith(tried))) continue;
                spot = tried;
                break;
            }
            taken.Add(spot);
            Canvas.SetLeft(label, spot.X);
            Canvas.SetTop(label, spot.Y);
            _canvas.Children.Add(label);
        }
    }

    /// <summary>A crowded window as a few areas, each with one big number.</summary>
    public void ShowAreas(IReadOnlyList<Rect> areas)
    {
        if (CoverAll(areas) is not var (all, scale)) return;
        for (var i = 0; i < areas.Count; i++)
        {
            var outline = Outline(areas[i], all, scale, 1, fill: true);
            _canvas.Children.Add(outline);
            var label = Label((i + 1).ToString(), 17);
            label.Padding = new Thickness(8, 1, 8, 2);
            label.CornerRadius = new CornerRadius(6);
            label.Measure(new Size(200, 100));
            // On the area's top left corner; small areas keep their words readable that way.
            Canvas.SetLeft(label, Math.Max(0, Canvas.GetLeft(outline) - 4));
            Canvas.SetTop(label, Math.Max(0, Canvas.GetTop(outline) - label.DesiredSize.Height * 0.4));
            Panel.SetZIndex(label, 1);
            _canvas.Children.Add(label);
        }
    }

    private Border Outline(Rect area, Rect all, double scale, double opacity, bool fill)
    {
        area.Inflate(3, 3);
        var gold = ((SolidColorBrush)FindResource("Gold")).Color;
        var outline = new Border
        {
            Width = area.Width / scale, Height = area.Height / scale, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1.5),
            BorderBrush = new SolidColorBrush(gold) { Opacity = opacity },
            Background = fill ? new SolidColorBrush(Color.FromArgb(0x16, gold.R, gold.G, gold.B)) : null,
        };
        Canvas.SetLeft(outline, Math.Max(0, (area.X - all.X) / scale));
        Canvas.SetTop(outline, Math.Max(0, (area.Y - all.Y) / scale));
        return outline;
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
