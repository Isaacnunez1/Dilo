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
        all.Inflate(48, 20);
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
        var things = places.Select(p => new Rect((p.X - all.X) / scale, (p.Y - all.Y) / scale, p.Width / scale, p.Height / scale)).ToList();
        // A list of short rows gets smaller labels, so each fits beside its own row.
        var tight = things.Count > 1 && things.Select(t => t.Height).OrderBy(v => v).ElementAt(things.Count / 2) < 19;
        for (var i = 0; i < things.Count; i++)
        {
            var label = Label((i + 1).ToString(), tight ? 9.5 : 11.5, tight);
            label.Measure(new Size(200, 100));
            var size = label.DesiredSize;
            var thing = things[i];
            var middle = thing.Y + (thing.Height - size.Height) / 2;
            // Just left of the thing where that space is empty, so its words stay readable: the usual case in a list.
            // Otherwise on its top left corner, and never one label on top of another.
            var x = Math.Max(0, thing.X - size.Width * 0.45);
            var y = Math.Max(0, thing.Y - size.Height * 0.35);
            var spot = new Rect(x, y, size.Width, size.Height);
            var tries = new (Rect Spot, bool Beside)[]
            {
                (new Rect(thing.X - size.Width - 2, middle, size.Width, size.Height), true),
                (new Rect(thing.X - 2 * size.Width - 4, middle, size.Width, size.Height), true),
                (spot, false),
                (new Rect(x + size.Width + 1, y, size.Width, size.Height), false),
                (new Rect(x, y + size.Height + 1, size.Width, size.Height), false),
                (new Rect(x + size.Width + 1, y + size.Height + 1, size.Width, size.Height), false),
                (new Rect(x + 2 * size.Width + 2, y, size.Width, size.Height), false),
            };
            foreach (var (tried, beside) in tries)
            {
                if (tried.X < 0 || tried.Y < 0 || taken.Any(t => t.IntersectsWith(tried))) continue;
                if (beside && things.Where((_, n) => n != i).Any(t => t.IntersectsWith(tried))) continue;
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

    private Border Label(string text, double size, bool tight = false)
    {
        var words = new TextBlock { Text = text, FontFamily = (FontFamily)FindResource("Sans"), FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("GoldLight") };
        if (tight) { words.LineHeight = Math.Round(size * 1.15); words.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; }
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xEE, 0x0A, 0x0A, 0x0C)), BorderBrush = (Brush)FindResource("Gold"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(tight ? 3 : 4), Padding = tight ? new Thickness(3, 0, 3, 0) : new Thickness(4, 0, 4, 1), Child = words,
        };
    }
}
