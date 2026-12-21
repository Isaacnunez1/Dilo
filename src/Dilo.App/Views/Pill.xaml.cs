using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Dilo.App.Platform;

namespace Dilo.App.Views;

/// <summary>
/// Dilo's only presence while you dictate: a small dark pill at the foot of the screen.
/// Listening: gold bars that follow your voice. Writing: the bars ripple. Then a tick, or a short message.
/// </summary>
public partial class Pill : Window
{
    private const int BarCount = 11;
    private readonly Rectangle[] _bars = new Rectangle[BarCount];
    private readonly double[] _heights = new double[BarCount];
    private readonly DispatcherTimer _frame = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DispatcherTimer _hide = new();
    private readonly Random _random = new();
    private Mode _mode = Mode.Hidden;
    private float _level;
    private double _t;

    private enum Mode { Hidden, Listening, Writing, Message }

    public Pill()
    {
        InitializeComponent();
        for (var i = 0; i < BarCount; i++)
        {
            _bars[i] = new Rectangle
            {
                Width = 3, Height = 3, RadiusX = 1.5, RadiusY = 1.5, Margin = new Thickness(1.5, 0, 1.5, 0),
                Fill = (Brush)FindResource(i == BarCount / 2 ? "GoldLight" : "Gold"), VerticalAlignment = VerticalAlignment.Center,
            };
            Bars.Children.Add(_bars[i]);
        }
        _frame.Tick += (_, _) => Animate();
        _hide.Tick += (_, _) => { _hide.Stop(); HideNow(); };
        SourceInitialized += (_, _) =>
        {
            // Never takes focus, never catches clicks, never shows in Alt + Tab.
            var h = new WindowInteropHelper(this).Handle;
            var ex = Native.GetWindowLongW(h, Native.GWL_EXSTYLE);
            Native.SetWindowLongW(h, Native.GWL_EXSTYLE, ex | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT);
        };
    }

    /// <summary>The voice's loudness, from the microphone thread.</summary>
    public void SetLevel(float level) => _level = level;

    public void Listening()
    {
        _mode = Mode.Listening;
        _level = 0;
        Bars.Visibility = Visibility.Visible;
        Bars.Opacity = 1;
        Check.Visibility = Visibility.Collapsed;
        Label.Visibility = Visibility.Collapsed;
        ShowAtFoot();
    }

    /// <summary>"Writing" while the last words are heard, then "Polishing" while the AI looks them over.</summary>
    public void Writing(string label = "Writing")
    {
        _mode = Mode.Writing;
        Bars.Visibility = Visibility.Visible;
        Bars.Opacity = 0.75;
        Label.Text = label;
        Label.Visibility = Visibility.Visible;
        ShowAtFoot();
    }

    /// <summary>A tick, briefly, once the words are typed.</summary>
    public void Done(string? note = null, double seconds = 0.7)
    {
        _mode = Mode.Message;
        Bars.Visibility = Visibility.Collapsed;
        Check.Visibility = Visibility.Visible;
        Label.Text = note ?? "";
        Label.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;
        ShowAtFoot();
        HideIn(seconds);
    }

    public void Message(string text, double seconds = 3)
    {
        _mode = Mode.Message;
        Bars.Visibility = Visibility.Collapsed;
        Check.Visibility = Visibility.Collapsed;
        Label.Text = text;
        Label.Margin = new Thickness(0, 0, 0, 1);
        Label.Visibility = Visibility.Visible;
        ShowAtFoot();
        HideIn(seconds);
    }

    public void HideNow()
    {
        _mode = Mode.Hidden;
        _frame.Stop();
        _hide.Stop();
        Hide();
        Label.Margin = new Thickness(10, 0, 0, 1);
    }

    private void HideIn(double seconds)
    {
        _hide.Stop();
        _hide.Interval = TimeSpan.FromSeconds(seconds);
        _hide.Start();
    }

    private void ShowAtFoot()
    {
        _hide.Stop();
        if (!IsVisible) Show();
        if (_mode is Mode.Listening or Mode.Writing) _frame.Start(); else _frame.Stop();
        UpdateLayout();
        // Bottom middle of the screen the mouse is on, above the taskbar.
        var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = ActualWidth * dpi.DpiScaleX;
        var height = ActualHeight * dpi.DpiScaleY;
        Left = (screen.Left + (screen.Width - width) / 2) / dpi.DpiScaleX;
        Top = (screen.Bottom - height - 36 * dpi.DpiScaleY) / dpi.DpiScaleY;
    }

    private void Animate()
    {
        _t += 0.033;
        for (var i = 0; i < BarCount; i++)
        {
            var centre = 1 - Math.Abs(i - BarCount / 2) / (double)(BarCount / 2 + 1); // taller in the middle
            double target = _mode switch
            {
                Mode.Listening => 3 + 19 * _level * (0.45 + 0.55 * centre) * (0.75 + 0.5 * _random.NextDouble()),
                Mode.Writing => 4 + 7 * (0.5 + 0.5 * Math.Sin(_t * 7 - i * 0.6)),
                _ => 3,
            };
            _heights[i] += (target - _heights[i]) * 0.45;
            _bars[i].Height = Math.Max(3, _heights[i]);
        }
    }

    /// <summary>For screenshots: draw the pill in a given state without the timer.</summary>
    internal void Freeze(float level, bool writing)
    {
        _level = level;
        _mode = writing ? Mode.Writing : Mode.Listening;
        _t = 0.4;
        for (var k = 0; k < 12; k++) Animate();
        _frame.Stop();
    }
}
