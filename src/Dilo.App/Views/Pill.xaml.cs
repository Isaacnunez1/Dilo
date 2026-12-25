using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Dilo.App.Platform;
using Dilo.Core.Storage;
using Dilo.Core.Text;

namespace Dilo.App.Views;

/// <summary>
/// Dilo's only presence while you dictate: a small dark pill at the top of the screen (or where the person put it).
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

    private enum Mode { Hidden, Listening, Writing, Message, Review, Rest }

    /// <summary>Where the pill sits on the screen (from the settings).</summary>
    public PillPlace Place { get; set; } = PillPlace.TopMiddle;

    /// <summary>What the review needs: the words typed, their alternatives, and how to swap or keep one.</summary>
    internal sealed record ReviewActions(
        Func<Piece, IReadOnlyList<string>> AlternativesOf,
        Func<int, string, Task<IReadOnlyList<Piece>?>> Swap,
        Action<string> AddWord,
        Func<string, bool> IsMyWord,
        Action CopyAll);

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
        SourceInitialized += (_, _) => Clickable(false);
        Hint.MouseLeftButtonUp += (_, _) => _hintAction?.Invoke();
        // While the mouse is on it, the review stays.
        MouseEnter += (_, _) => { if (_mode == Mode.Review) _hide.Stop(); };
        MouseLeave += (_, _) => { if (_mode == Mode.Review) HideIn(2.5); };
    }

    /// <summary>
    /// Never takes focus and never shows in Alt + Tab. Clicks pass through it, except while a review is shown,
    /// so the app being written in keeps its cursor.
    /// </summary>
    private void Clickable(bool on)
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        var ex = Native.GetWindowLongW(h, Native.GWL_EXSTYLE) | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
        ex = on ? ex & ~Native.WS_EX_TRANSPARENT : ex | Native.WS_EX_TRANSPARENT;
        Native.SetWindowLongW(h, Native.GWL_EXSTYLE, ex);
        IsHitTestVisible = on;
    }

    /// <summary>Back to the plain pill: one line, nothing to click.</summary>
    private void Plain()
    {
        WordsPanel.Visibility = Visibility.Collapsed;
        OptionsBox.Visibility = Visibility.Collapsed;
        Hint.Visibility = Visibility.Collapsed;
        Label.Inlines.Clear();
        Label.TextWrapping = TextWrapping.NoWrap;
        Label.TextTrimming = TextTrimming.CharacterEllipsis;
        Label.MaxWidth = 360;
        Label.Padding = new Thickness(0);
        Shell.CornerRadius = new CornerRadius(17);
        Shell.BorderBrush = (Brush)FindResource("HairlineStrong");
        _command = false;
        Clickable(false);
    }

    /// <summary>
    /// Something Dilo is telling the person: shown whole, on as many lines as it takes, never cut off with "…".
    /// (The words being dictated are another matter: there, only the latest fit, on one line.)
    /// </summary>
    private void Whole()
    {
        Label.TextWrapping = TextWrapping.Wrap;
        Label.TextTrimming = TextTrimming.None;
        Label.MaxWidth = 460;
        Label.Padding = new Thickness(0, 7, 0, 7);
    }

    /// <summary>Long enough to read it: a few seconds, and more for more words.</summary>
    public static double TimeToRead(string? text, double atLeast) =>
        Math.Clamp(Math.Max(atLeast, 2.2 + 0.06 * (text?.Length ?? 0)), 0.5, 14);

    /// <summary>The command key is held: what's said will be carried out, not typed. The pill says so.</summary>
    private bool _command;
    private string _role = "Command";

    /// <summary>Shows the words while the person talks: what's finished, then a fainter guess at what's still going.</summary>
    public void SetLive(string done, string partial)
    {
        if (_mode != Mode.Listening) return;
        const int Show = 44;
        var all = (done + (done.Length > 0 && partial.Length > 0 ? " " : "") + partial);
        if (all.Length == 0) { if (!_command) Label.Visibility = Visibility.Collapsed; return; }
        var cut = Math.Max(0, all.Length - Show);
        if (cut > 0)
        {
            var space = all.IndexOf(' ', cut);
            cut = space > 0 && space < all.Length - 10 ? space + 1 : cut;
        }
        var doneShown = cut >= done.Length ? "" : done[cut..];
        var partialStart = Math.Max(0, cut - done.Length - (done.Length > 0 ? 1 : 0));
        var partialShown = partial.Length == 0 ? "" : partial[Math.Min(partial.Length, partialStart)..];
        Label.Inlines.Clear();
        if (_command) Label.Inlines.Add(new Run(_role + "  ") { Foreground = (Brush)FindResource("Gold") });
        if (cut > 0) Label.Inlines.Add(new Run("…") { Foreground = (Brush)FindResource("Faint") });
        Label.Inlines.Add(new Run(doneShown) { Foreground = (Brush)FindResource("Text") });
        if (partialShown.Length > 0)
            Label.Inlines.Add(new Run((doneShown.Length > 0 ? " " : "") + partialShown) { Foreground = (Brush)FindResource("Muted") });
        Label.Visibility = Visibility.Visible;
        ShowAtFoot();
    }

    private IReadOnlyList<Piece> _pieces = [];
    private ReviewActions? _actions;
    private int _chosen = -1;
    private Action? _hintAction;

    /// <summary>After a voice command rewrote text: a small "Rewritten · Undo".</summary>
    internal void Rewritten(Action undo, string done = "Rewritten")
    {
        Plain();
        _mode = Mode.Review;
        _pieces = [];
        _frame.Stop();
        Bars.Visibility = Visibility.Collapsed;
        Check.Visibility = Visibility.Visible;
        Whole();
        Label.Text = done;
        Label.Visibility = Visibility.Visible;
        Hint.Text = "Undo";
        _hintAction = undo;
        Hint.Visibility = Visibility.Visible;
        Clickable(true);
        ShowAtFoot();
        HideIn(6);
    }

    /// <summary>
    /// After typing: the words as typed, changed ones underlined in gold. Clicking a word shows what else it
    /// could be; picking one changes it where it was typed.
    /// </summary>
    internal void Review(IReadOnlyList<Piece> pieces, ReviewActions actions, double seconds = 6)
    {
        _mode = Mode.Review;
        _pieces = pieces;
        _actions = actions;
        _chosen = -1;
        _frame.Stop();
        Bars.Visibility = Visibility.Collapsed;
        Check.Visibility = Visibility.Visible;
        Label.Inlines.Clear();
        var fixedCount = pieces.Count(p => p.Changed);
        Label.Text = fixedCount == 0 ? "Typed" : fixedCount == 1 ? "1 word fixed" : $"{fixedCount} words fixed";
        Label.Visibility = Visibility.Visible;
        // Small and out of the way: the words only open when "Change" is clicked.
        Hint.Text = "Change";
        _hintAction = Expand;
        Hint.Visibility = Visibility.Visible;
        WordsPanel.Visibility = Visibility.Collapsed;
        OptionsBox.Visibility = Visibility.Collapsed;
        Clickable(true);
        ShowAtFoot();
        HideIn(seconds);
    }

    /// <summary>Opens the words, to pick one to change.</summary>
    internal void Expand()
    {
        if (_mode != Mode.Review) return;
        _hide.Stop();
        Hint.Visibility = Visibility.Collapsed;
        Label.Text = _pieces.Any(p => p.Changed) ? "Gold words were fixed · click any word to change it" : "Click any word to change it";
        Shell.CornerRadius = new CornerRadius(14);
        BuildWords();
        ShowAtFoot();
        if (!IsMouseOver) HideIn(8);
    }

    private void BuildWords()
    {
        WordsPanel.Children.Clear();
        for (var i = 0; i < _pieces.Count; i++)
        {
            var p = _pieces[i];
            var index = i;
            var word = new TextBlock
            {
                Text = Changes.Words(p), FontFamily = (FontFamily)FindResource("Sans"), FontSize = 14,
                Foreground = (Brush)FindResource(p.Changed ? "GoldLight" : "Text"),
                Padding = new Thickness(2, 1, 2, 2), Cursor = Cursors.Hand,
                Background = i == _chosen ? (Brush)FindResource("GoldWash") : Brushes.Transparent,
                ToolTip = p.Heard is { Length: > 0 } h ? $"Heard “{h}”" : null,
            };
            if (p.Changed) word.TextDecorations = new TextDecorationCollection { new TextDecoration(TextDecorationLocation.Underline, new Pen((Brush)FindResource("Gold"), 1) { DashStyle = DashStyles.Dot }, 2, TextDecorationUnit.Pixel, TextDecorationUnit.Pixel) };
            word.MouseLeftButtonUp += (_, _) => Choose(index);
            var after = p.Text[Changes.Words(p).Length..];
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(word);
            if (after.Length > 0)
                panel.Children.Add(new TextBlock { Text = after, FontFamily = (FontFamily)FindResource("Sans"), FontSize = 14, Foreground = (Brush)FindResource("Text"), Padding = new Thickness(0, 1, 0, 2) });
            WordsPanel.Children.Add(panel);
        }
        WordsPanel.Visibility = Visibility.Visible;
    }

    /// <summary>For checks and screenshots: whether a review is up, and how many words it shows.</summary>
    internal bool Reviewing => _mode == Mode.Review && IsVisible;
    internal int ShownWords => WordsPanel.Children.Count;
    internal int ShownOptions => OptionsBox.Visibility == Visibility.Visible ? OptionsPanel.Children.Count : 0;

    internal void Choose(int index)
    {
        if (_actions is not { } actions || index >= _pieces.Count) return;
        if (WordsPanel.Visibility != Visibility.Visible) Expand();
        _hide.Stop();
        _chosen = index;
        BuildWords();
        var piece = _pieces[index];
        var current = Changes.Words(piece).Trim();
        OptionsPanel.Children.Clear();
        var alternatives = actions.AlternativesOf(piece);
        foreach (var alt in alternatives)
            OptionsPanel.Children.Add(Option(alt.Length == 0 ? "(remove it)" : alt, primary: true, async () => await SwapAsync(index, alt)));
        if (alternatives.Count == 0)
            OptionsPanel.Children.Add(new TextBlock { Text = "Nothing else it sounds like.", FontFamily = (FontFamily)FindResource("Sans"), FontSize = 12, Foreground = (Brush)FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 12, 0) });
        var plain = new string(current.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '\'' or '-').ToArray()).Trim();
        if (plain.Length >= 3 && !actions.IsMyWord(plain))
            OptionsPanel.Children.Add(Option($"Add “{plain}” to my words", primary: false, () =>
            {
                actions.AddWord(plain);
                Message($"“{plain}” is in your words now.", 1.6);
                return Task.CompletedTask;
            }));
        OptionsPanel.Children.Add(Option("Copy all", primary: false, () => { actions.CopyAll(); Message("Copied", 1); return Task.CompletedTask; }));
        OptionsBox.Visibility = Visibility.Visible;
        ShowAtFoot();
        if (!IsMouseOver) HideIn(8);
    }

    private FrameworkElement Option(string text, bool primary, Func<Task> act)
    {
        var b = new Button
        {
            Content = text, Style = (Style)FindResource(primary ? "GhostButton" : "LinkButton"), Margin = new Thickness(0, 2, 12, 2),
            Focusable = false, Padding = primary ? new Thickness(12, 4, 12, 5) : new Thickness(2),
        };
        b.Click += async (_, _) => await act();
        return b;
    }

    private async Task SwapAsync(int index, string words)
    {
        if (_actions is null) return;
        OptionsPanel.IsEnabled = false;
        var swapped = await _actions.Swap(index, words);
        OptionsPanel.IsEnabled = true;
        if (swapped is null) return; // the caller said why
        _pieces = swapped;
        _chosen = -1;
        BuildWords();
        OptionsBox.Visibility = Visibility.Collapsed;
        Label.Text = "Changed";
        ShowAtFoot();
        HideIn(IsMouseOver ? 6 : 2.5);
    }

    /// <summary>The voice's loudness, from the microphone thread.</summary>
    public void SetLevel(float level) => _level = level;

    /// <param name="label">What this key does when it isn't plain dictation: "Command", "To Claude".</param>
    public void Listening(bool command = false, string? label = null)
    {
        Plain();
        _mode = Mode.Listening;
        _role = label ?? "Command";
        command |= label is not null;
        _command = command;
        if (command) Shell.BorderBrush = (Brush)FindResource("Gold");
        Label.Margin = new Thickness(10, 0, 0, 1);
        _level = 0;
        Bars.Visibility = Visibility.Visible;
        Bars.Opacity = 1;
        Check.Visibility = Visibility.Collapsed;
        Label.Visibility = command ? Visibility.Visible : Visibility.Collapsed;
        if (command) Label.Inlines.Add(new Run(_role) { Foreground = (Brush)FindResource("Gold") });
        ShowAtFoot();
    }

    /// <summary>"Writing" while the last words are heard, then "Polishing" while the AI looks them over.</summary>
    /// <summary>Showing "Writing" (or "Thinking", "Looking"): something is expected to follow.</summary>
    public bool Working => _mode == Mode.Writing;

    public void Writing(string label = "Writing")
    {
        Plain();
        _mode = Mode.Writing;
        Label.Margin = new Thickness(10, 0, 0, 1);
        Bars.Visibility = Visibility.Visible;
        Bars.Opacity = 0.75;
        Label.Text = label;
        Label.Visibility = Visibility.Visible;
        ShowAtFoot();
    }

    /// <summary>A tick, briefly, once the words are typed.</summary>
    public void Done(string? note = null, double seconds = 0.7)
    {
        Plain();
        _mode = Mode.Message;
        Bars.Visibility = Visibility.Collapsed;
        Check.Visibility = Visibility.Visible;
        Whole();
        Label.Text = note ?? "";
        Label.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;
        ShowAtFoot();
        // A bare tick can go quickly; words stay long enough to be read.
        HideIn(note is null ? seconds : TimeToRead(note, Math.Max(seconds, 2)));
    }

    public void Message(string text, double seconds = 3)
    {
        Plain();
        _mode = Mode.Message;
        Bars.Visibility = Visibility.Collapsed;
        Check.Visibility = Visibility.Collapsed;
        Whole();
        Label.Text = text;
        Label.Margin = new Thickness(0, 0, 0, 1);
        Label.Visibility = Visibility.Visible;
        ShowAtFoot();
        HideIn(TimeToRead(text, Math.Max(seconds, 3.5)));
    }

    /// <summary>A message with something to click is showing. For CI checks.</summary>
    internal bool Offering => _mode == Mode.Message && Hint.Visibility == Visibility.Visible && IsVisible;

    /// <summary>A message with one thing to click ("Type it instead").</summary>
    internal void Offer(string text, string action, Action act, double seconds = 7)
    {
        Message(text, seconds);
        Hint.Text = action;
        _hintAction = () => { HideNow(); act(); };
        Hint.Visibility = Visibility.Visible;
        Clickable(true);
        ShowAtFoot();
        HideIn(TimeToRead(text, Math.Max(seconds, 3.5)));
    }

    private string? _resting;
    /// <summary>What the pill says between commands while hands-free is on.</summary>
    public string? Resting => _resting;
    /// <summary>Nothing is being shown that a short note would push aside.</summary>
    public bool Quiet => _mode is Mode.Hidden or Mode.Rest;

    /// <summary>What stays in the pill between other things while hands-free is on (the microphone is open), or null.</summary>
    public void Rest(string? text)
    {
        if (_resting == text) return;
        _resting = text;
        if (_mode is Mode.Hidden or Mode.Rest) HideNow();
    }

    private void ShowRest()
    {
        Plain();
        _mode = Mode.Rest;
        Bars.Visibility = Visibility.Collapsed;
        Check.Visibility = Visibility.Collapsed;
        Whole();
        Label.Inlines.Add(new Run("●  ") { Foreground = (Brush)FindResource("Gold"), FontSize = 8 });
        Label.Inlines.Add(new Run(_resting) { Foreground = (Brush)FindResource("Muted") });
        Label.Margin = new Thickness(0, 0, 0, 1);
        Label.Visibility = Visibility.Visible;
        ShowAtFoot();
    }

    public void HideNow()
    {
        if (_resting is not null) { _hide.Stop(); ShowRest(); return; }
        _mode = Mode.Hidden;
        _frame.Stop();
        _hide.Stop();
        Hide();
        Plain();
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
        // On the screen the mouse is on, where the person chose: top middle (out of the way of chat boxes, which
        // sit at the bottom), top right, or bottom middle above the taskbar.
        var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = ActualWidth * dpi.DpiScaleX;
        var height = ActualHeight * dpi.DpiScaleY;
        var gap = 6 * dpi.DpiScaleY;
        double left = Place == PillPlace.TopRight ? screen.Right - width - 12 * dpi.DpiScaleX : screen.Left + (screen.Width - width) / 2;
        double top = Place == PillPlace.BottomMiddle ? screen.Bottom - height - 30 * dpi.DpiScaleY : screen.Top + gap;
        Left = left / dpi.DpiScaleX;
        Top = top / dpi.DpiScaleY;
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
