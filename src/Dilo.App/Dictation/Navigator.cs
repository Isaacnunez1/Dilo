using System.Windows;
using Dilo.App.Platform;
using Dilo.App.Views;
using Dilo.Core.Text;

namespace Dilo.App.Dictation;

/// <summary>
/// Gets around the PC by voice: clicks what's named in the window in front, scrolls, switches windows, opens apps
/// and pages. It uses the real mouse and keyboard, so it works in every app that lets itself be used.
/// </summary>
internal sealed partial class Navigator(DiloHost host)
{
    private const int MostThings = 600;
    /// <summary>More numbers than this on the screen at once is too many to scan: the window is shown as areas first.</summary>
    public const int MostAtOnce = 40;
    public const int MostInAnArea = 30;
    private IReadOnlyList<IReadOnlyList<Clickable>> _areas = [];
    /// <summary>The areas the numbers now shown were picked from: "go back" shows them again.</summary>
    private IReadOnlyList<IReadOnlyList<Clickable>> _areasWere = [];
    private Marks? _marks;
    private IReadOnlyList<Clickable> _numbered = [];
    private NavKind _numberedFor = NavKind.Click;
    private Rect? _grid;
    private IntPtr _markedWindow;
    private Navigation? _pending; // "click Reply and type hello", while "which Reply?" is being asked
    private readonly System.Windows.Threading.DispatcherTimer _stale = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private DateTime _markedAt;
    private Native.RECT _markedRect;

    public bool MarksShown => _numbered.Count > 0 || _grid is not null || _areas.Count > 0;
    /// <summary>The numbered areas of a crowded window (for CI checks).</summary>
    public IReadOnlyList<IReadOnlyList<Clickable>> Areas => _areas;
    /// <summary>What the numbers on the screen stand for (for CI checks).</summary>
    public IReadOnlyList<Clickable> Numbered => _numbered;
    /// <summary>The marks window, for pictures.</summary>
    public Marks? MarksWindow => _marks;

    /// <summary>Does it. False when the thing named isn't there, so the words can be typed instead.</summary>
    /// <param name="orType">What was said will be typed if this returns false, so nothing is said about it.</param>
    /// <param name="silent">Say nothing when it isn't found: the caller tells the person, or has another way.</param>
    /// <summary>
    /// The last thing asked was understood and tried, but didn't get where it was going (the browser wouldn't show the
    /// tab), and the person has been told. Nothing that was to follow there ("… and type hello") may be done.
    /// </summary>
    public bool Stopped { get; private set; }

    public async Task<bool> RunAsync(Navigation go, bool orType, bool silent = false)
    {
        _silent = silent;
        _careful = orType;
        Stopped = false;
        // Anything else that's asked ends a scroll that was going by itself.
        if (!(go.Kind == NavKind.Scroll && go.Pace > 0)) StopGlide();
        var pill = host.Pill;
        var front = Native.GetForegroundWindow();
        if (MarksShown && front != _markedWindow) HideMarks(); // the numbers were about another window
        // Something else was asked while the window switcher was up: it goes away first.
        if (SwitcherOpen && !(go.Kind == NavKind.Window && go.Target.StartsWith("switcher", StringComparison.Ordinal)))
        {
            var was = _switcher;
            _switcher = IntPtr.Zero;
            Native.Chord([Native.VK_ESCAPE]);
            for (var i = 0; i < 20 && Native.GetForegroundWindow() == was; i++) await Task.Delay(50);
            front = Native.GetForegroundWindow();
        }

        switch (go.Kind)
        {
            case NavKind.Hide:
                HideMarks();
                pill.HideNow();
                return true;
            case NavKind.ShowNumbers:
                return await ShowNumbersAsync(front, go.Target, everything: go.Amount == 0);
            case NavKind.ShowGrid:
                HideMarks();
                var screen = System.Windows.Forms.Screen.FromHandle(front).Bounds;
                SetGrid(new Rect(screen.X, screen.Y, screen.Width, screen.Height), front);
                pill.Message("Say a number to zoom in, or “click five”.", 3);
                return true;
            case NavKind.Number:
                return await NumberAsync(go);
            case NavKind.Site:
                Desk.OpenPage("https://" + go.Target);
                pill.Done(go.Target, 1.2);
                return true;
            case NavKind.Search:
                if (go.Amount == 0 && orType && !Desk.BrowserInFront) return false;
                Desk.OpenPage("https://www.google.com/search?q=" + Uri.EscapeDataString(go.Target));
                pill.Done("Searching", 1.2);
                return true;
            case NavKind.Go:
                if (await GoAsync(go, orType)) return Stopped || await ThenTypeAsync(go);
                break;
            case NavKind.Chat:
                if (await ChatAsync(go.Target)) return Stopped || await ThenTypeAsync(go);
                break;
        }
        if (go.Kind is NavKind.Go or NavKind.Chat) return NotFound(go.Target, orType);

        // The rest acts on the window in front.
        if (Native.ForegroundApp().Elevated && !Native.SelfElevated())
        {
            pill.Message("That app runs as administrator, so Dilo can't control it.", 3);
            return true;
        }
        switch (go.Kind)
        {
            case NavKind.Keys when go.Target == "back" && _areasWere.Count > 0 && _numbered.Count > 0:
                var were = _areasWere;
                var window = _markedWindow;
                HideMarks();
                _areas = were;
                _markedWindow = window;
                MarksVersion++; (_marks ??= new Marks()).ShowAreas(_areas.Select(Around).ToList());
                Watch(window);
                pill.Message("Say an area's number to see its numbers.", 3);
                return true;
            case NavKind.Keys:
                HideMarks();
                await Typist.WaitForKeysUpAsync();
                for (var i = 0; i < go.Amount; i++)
                {
                    Native.Chord(go.Chord);
                    if (go.Amount > 1) await Task.Delay(25);
                }
                pill.Done(Capital(go.Target), 0.8);
                return true;
            case NavKind.Find:
                await Typist.WaitForKeysUpAsync();
                Native.Chord([Native.VK_CONTROL, 'F']);
                await Task.Delay(300);
                await Typist.TypeAsync(go.Target, host.Settings.RestoreClipboard, canType: true);
                pill.Done("Find", 0.8);
                return true;
            case NavKind.Scroll:
                await ScrollAsync(go, front);
                return true;
            case NavKind.Window:
                if (go.Target.StartsWith("switcher", StringComparison.Ordinal)) { HideMarks(); return await SwitcherAsync(go.Target, go.Amount, front); }
                if (go.Of is not { } of) return await WindowAsync(go.Target, front);
                // "Close Chrome": that window, wherever it is.
                var all = Desk.Windows();
                var closing = go.Target == "close";
                // Closing is the one thing here that can lose work, so it takes the name strictly: the app by that name,
                // never one that only sounds like it. And a browser window that merely shows the page named ("close
                // Claude", "close YouTube") loses that tab, not the window with all its other tabs.
                var named = Desk.Find(AppWords(of), all, byAppOnly: closing, near: !closing);
                if (named is null && closing && Desk.Find(AppWords(of), all, near: false) is { } titled)
                {
                    if (!Desk.IsBrowser(titled)) named = titled;
                    else
                    {
                        HideMarks();
                        if (titled.Handle != front && !await Desk.ShowAsync(titled.Handle)) return NotFound(of, orType);
                        await Task.Delay(120);
                        Native.Chord([Native.VK_CONTROL, 'W']);
                        pill.Done("Closed the tab", 1);
                        return true;
                    }
                }
                if (named is null) return NotFound(of, orType);
                // Moved to another screen, it comes to the front too: what's said next ("maximize it") is about it.
                if (go.Target.StartsWith("monitor", StringComparison.Ordinal) && named.Handle != front) await Desk.ShowAsync(named.Handle);
                return await WindowAsync(go.Target, named.Handle);
            case NavKind.Click or NavKind.DoubleClick or NavKind.RightClick:
                if (_grid is { } g && go.Target.Length == 0) { HideMarks(); await ClickAtAsync(Middle(g), go.Kind); return true; }
                if (go.Target.Length == 0)
                {
                    await Typist.WaitForKeysUpAsync();
                    Press(go.Kind);
                    pill.Done("Clicked", 0.8);
                    return true;
                }
                // "Hit the road." while writing: only what's plainly the name of something to click, never a word in some text.
                var careful = orType && go.Loose;
                return await ClickNamedAsync(go.Target, go.Kind, front, onlySure: careful, startsOnly: careful) switch
                {
                    Found.Clicked => await ThenTypeAsync(go),
                    Found.Asked => await ThenTypeAsync(go),
                    _ => NotFound(go.Target, orType),
                };
        }
        return false;
    }

    /// <summary>The names of what's on the screen in the window in front, for the AI to look a name up in.</summary>
    public async Task<IReadOnlyList<string>> SeenAsync()
    {
        var things = await ScreenReader.ReadAsync(Native.GetForegroundWindow(), seconds: 2.5);
        return things.Where(t => t.Named is { OnScreen: true, Name.Length: > 0 }).Select(t => t.Named.Name.ReplaceLineEndings(" ")).Distinct().Take(120).ToList();
    }

    private bool _silent;
    /// <summary>The words may be typed instead, so nothing is clicked on a guess.</summary>
    private bool _careful;

    private bool NotFound(string name, bool orType)
    {
        if (!orType && !_silent) host.Pill.Message($"Dilo didn't find “{name}” here. Say “show numbers” to pick by number.", 3);
        return false;
    }

    // ---- Clicking ----

    private enum Found { No, Clicked, Asked }

    /// <param name="near">The one thing that sounds like it will do: for going to a chat or a page, where a wrong guess costs nothing.</param>
    private async Task<Found> ClickNamedAsync(string said, NavKind how, IntPtr window, bool onlySure = false, bool startsOnly = false, bool near = false)
    {
        host.Pill.Writing("Looking");
        var things = await ScreenReader.ReadAsync(window);
        var match = NameMatch.Find(said, things.Select(t => t.Named).ToList(), startsOnly: startsOnly);
        if (match.Indexes.Count == 0 && !onlySure)
        {
            // Not something that says it can be clicked: any text or picture with that name.
            things = await ScreenReader.ReadAsync(window, words: true);
            match = NameMatch.Find(said, things.Select(t => t.Named).ToList());
        }
        if (near && match is { Sure: false, Indexes.Count: 1 }) match = match with { Sure = true };
        if (match.Indexes.Count == 0 || onlySure && !match.Sure) return Found.No;

        var choices = match.Indexes.Select(i => things[i]).ToList();
        if (choices.Count > 1 && choices.All(c => c.Named.OnScreen))
        {
            // One inside the other is the same thing twice.
            var inner = choices.Where(c => !choices.Any(o => !ReferenceEquals(o, c) && c.Area.Contains(o.Area))).ToList();
            if (inner.Count > 0) choices = inner;
        }
        if (match.Sure && (choices.Count == 1 || !choices[0].Named.OnScreen))
        {
            var at = choices[0].Named.OnScreen ? choices[0].Area : await ScreenReader.RevealAsync(choices[0]);
            if (at is not { } area) return Found.No;
            HideMarks();
            await ClickAtAsync(Middle(area), how);
            host.Pill.Done(Short(choices[0].Named.Name), 1);
            return Found.Clicked;
        }
        choices = choices.Where(c => c.Named.OnScreen).ToList();
        if (choices.Count == 0) return Found.No;
        // Several, or only a near-miss: never click a guess.
        SetNumbers(choices, how, window);
        host.Pill.Message(choices.Count == 1 ? $"Did you mean “{Short(choices[0].Named.Name)}”? Say “one”." : "Which one? Say its number.", 5);
        return Found.Asked;
    }

    private async Task<bool> ShowNumbersAsync(IntPtr window, string kind, bool everything)
    {
        host.Pill.Writing("Looking");
        var all = (await ScreenReader.ReadAsync(window)).Where(t => t.Named.OnScreen).ToList();
        var things = all.Where(t => kind.Length == 0 || t.Named.Kind == kind || kind == "button" && t.Named.Kind is "checkbox" or "option").Take(MostThings).ToList();
        if (things.Count == 0)
        {
            HideMarks();
            host.Pill.Message(all.Count == 0 ? "This window doesn't say what's in it. Say “show grid” to point instead."
                : $"Dilo sees no {(kind == "box" ? "boxes" : kind + "s")} here. Say “show numbers” for everything.", 4);
            return true;
        }
        if (Present(things, window, everything)) host.Pill.Message("Say a number to click it.", 2.5);
        else host.Pill.Message($"{things.Count} things here. Say an area's number to see its numbers.", 4);
        return true;
    }

    /// <summary>Numbers on these things; when there are too many to scan, a few big numbered areas first. True when it's the numbers themselves.</summary>
    private bool Present(List<Clickable> things, IntPtr window, bool everything)
    {
        if (everything || things.Count <= MostAtOnce)
        {
            SetNumbers(things, NavKind.Click, window);
            return true;
        }
        var groups = Dilo.Core.Text.Areas.Split(things.Select(t => ScreenReader.BoxOf(t.Area)).ToList(), MostInAnArea);
        HideMarks();
        _areas = groups.Select(g => (IReadOnlyList<Clickable>)g.Select(i => things[i]).OrderBy(t => Math.Round(t.Area.Y / 12)).ThenBy(t => t.Area.X).ToList()).ToList();
        _markedWindow = window;
        MarksVersion++; (_marks ??= new Marks()).ShowAreas(_areas.Select(Around).ToList());
        Watch(window);
        return false;
    }

    /// <summary>Goes up each time numbers, areas or a grid are put on the screen: tells one lot of marks from the next.</summary>
    public int MarksVersion { get; private set; }

    /// <summary>
    /// While the command key is held: numbers on what can be clicked in the window in front, with nothing said about
    /// it. A number said with the key still held clicks it. False when there's nothing to number, the key was let go
    /// meanwhile, or marks are up already.
    /// </summary>
    public async Task<bool> NumbersWhileHeldAsync(IntPtr window, Func<bool> stillHeld)
    {
        if (MarksShown || SwitcherOpen || window == IntPtr.Zero || Desk.IsShell(window)) return false;
        var things = (await ScreenReader.ReadAsync(window, seconds: 4)).Where(t => t.Named.OnScreen).Take(MostThings).ToList();
        if (things.Count == 0 || !stillHeld() || MarksShown || SwitcherOpen || Native.GetForegroundWindow() != window) return false;
        Present(things, window, everything: false);
        return true;
    }

    private static Rect Around(IReadOnlyList<Clickable> things) => things.Select(t => t.Area).Aggregate(Rect.Union);

    private async Task<bool> NumberAsync(Navigation go)
    {
        var how = go.Target switch { "double" => NavKind.DoubleClick, "right" => NavKind.RightClick, _ => _numberedFor };
        if (_areas.Count > 0)
        {
            if (go.Amount < 1 || go.Amount > _areas.Count) { host.Pill.Message($"There's no area {go.Amount}. Say a number from 1 to {_areas.Count}.", 2.5); return true; }
            var area = _areas[go.Amount - 1];
            var all = _areas;
            SetNumbers(area, NavKind.Click, _markedWindow, Around(area));
            _areasWere = all;
            host.Pill.Message("Say a number to click it, or “go back” for the areas.", 3.5);
            return true;
        }
        if (_grid is { } grid)
        {
            if (go.Amount is < 1 or > 9) { host.Pill.Message("Say a number from 1 to 9.", 2); return true; }
            var cell = new Rect(grid.X + (go.Amount - 1) % 3 * grid.Width / 3, grid.Y + (go.Amount - 1) / 3 * grid.Height / 3, grid.Width / 3, grid.Height / 3);
            if (cell.Width < 24 || cell.Height < 24 || go.Target.Length > 0) { HideMarks(); await ClickAtAsync(Middle(cell), how); host.Pill.Done("Clicked", 0.8); return true; }
            SetGrid(cell, _markedWindow);
            host.Pill.Message("Say “click” to click the middle, or a number to zoom in.", 3);
            return true;
        }
        if (go.Amount < 1 || go.Amount > _numbered.Count) { host.Pill.Message($"There's no {go.Amount} here.", 2); return true; }
        var thing = _numbered[go.Amount - 1];
        var then = go.ThenType is { Length: > 0 } ? go : _pending is { } p ? go with { ThenType = p.ThenType, ThenEnter = p.ThenEnter } : go;
        HideMarks();
        // The page may have moved under the number (the mouse wheel, something loading): never click where the thing no longer is.
        if (thing.Element is not null && !(await ScreenReader.WhereNowAsync(thing) is { } now && now.Contains(Middle(thing.Area))))
        {
            host.Pill.Message("That's moved. Say “show numbers” again.", 2.5);
            return true;
        }
        go = then;
        await ClickAtAsync(Middle(thing.Area), how);
        host.Pill.Done(thing.Named.Name.Length > 0 ? Short(thing.Named.Name) : "Clicked", 1);
        return await ThenTypeAsync(go);
    }

    private static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    private static async Task ClickAtAsync(Point p, NavKind how)
    {
        await Typist.WaitForKeysUpAsync();
        Native.SetCursorPos((int)p.X, (int)p.Y);
        await Task.Delay(60); // pages react to the pointer arriving first
        Press(how);
        await Task.Delay(60);
    }

    private static void Press(NavKind how)
    {
        // Sent presses are the physical buttons: with the buttons swapped, the main click is the right one.
        var right = how == NavKind.RightClick != Native.ButtonsSwapped;
        uint down = right ? 0x0008u : 0x0002u, up = right ? 0x0010u : 0x0004u;
        Native.Send(Native.Mouse(down), Native.Mouse(up));
        if (how == NavKind.DoubleClick) Native.Send(Native.Mouse(down), Native.Mouse(up));
    }

    // ---- Numbers and grid ----

    private void SetNumbers(IReadOnlyList<Clickable> things, NavKind how, IntPtr window, Rect? within = null)
    {
        HideMarks();
        _numbered = things;
        _numberedFor = how;
        _markedWindow = window;
        MarksVersion++; (_marks ??= new Marks()).ShowNumbers(things.Select(t => t.Area).ToList(), within);
        Watch(window);
    }

    private void SetGrid(Rect area, IntPtr window)
    {
        _numbered = [];
        _numberedFor = NavKind.Click;
        _grid = area;
        _markedWindow = window;
        MarksVersion++; (_marks ??= new Marks()).ShowGrid(area);
        Watch(window);
    }

    /// <summary>Numbers don't outlive the window they're about: they go when it's no longer in front, moves, or after a minute.</summary>
    private void Watch(IntPtr window)
    {
        _markedAt = DateTime.UtcNow;
        Native.GetWindowRect(window, out _markedRect);
        if (_stale.Tag is null)
        {
            _stale.Tag = this;
            _stale.Tick += (_, _) =>
            {
                if (!MarksShown) { _stale.Stop(); return; }
                var front = Native.GetForegroundWindow();
                var same = _markedWindow == IntPtr.Zero || Native.GetWindowRect(_markedWindow, out var r)
                    && r.Left == _markedRect.Left && r.Top == _markedRect.Top && r.Right == _markedRect.Right && r.Bottom == _markedRect.Bottom;
                if (front != _markedWindow || !same || DateTime.UtcNow - _markedAt > TimeSpan.FromMinutes(2)) HideMarks();
            };
        }
        _stale.Start();
    }

    public void HideMarks()
    {
        _stale.Stop();
        _pending = null;
        _numbered = [];
        _areas = [];
        _areasWere = [];
        _grid = null;
        _marks?.Hide();
    }

    // ---- Moving about ----

    // ---- A scroll that keeps going ----

    private readonly System.Windows.Threading.DispatcherTimer _glide = new();
    private IntPtr _glideWindow;
    private int _glideStep;
    private bool _glideSideways;
    private Native.POINT _glideAt;
    private DateTime _glideSince;
    private bool _glideHooked;
    private (string Direction, DateTime At) _scrolled;

    /// <summary>The page is scrolling by itself ("keep scrolling down") until something stops it.</summary>
    public bool Gliding => _glide.IsEnabled;

    /// <summary>Stops a scroll that's going by itself. True if one was.</summary>
    public bool StopGlide()
    {
        if (!_glide.IsEnabled) return false;
        _glide.Stop();
        return true;
    }

    private void StartGlide(Navigation go, IntPtr front)
    {
        _glide.Stop();
        if (!_glideHooked) { _glideHooked = true; _glide.Tick += (_, _) => GlideTick(); }
        _glideWindow = front;
        _glideSideways = go.Target is "left" or "right";
        _glideStep = go.Target is "up" or "right" ? 120 : -120;
        _glide.Interval = TimeSpan.FromMilliseconds(go.Pace switch { 1 => 420, 3 => 85, _ => 200 });
        Native.GetCursorPos(out _glideAt);
        _glideSince = DateTime.UtcNow;
        _glide.Start();
        host.Pill.Message($"Scrolling {go.Target}. To stop: tap your command key, press Esc, or say “stop”. “Faster” and “slower” work too.", 6);
    }

    private void GlideTick()
    {
        // It stops by itself when the person takes over: another window, the mouse moved or clicked, Esc; and after a few minutes.
        var moved = Native.GetCursorPos(out var at) && (Math.Abs(at.X - _glideAt.X) > 60 || Math.Abs(at.Y - _glideAt.Y) > 60);
        var taken = Native.IsDown(Native.VK_ESCAPE) || Native.IsDown(0x01) || Native.IsDown(0x02);
        if (Native.GetForegroundWindow() != _glideWindow || moved || taken || DateTime.UtcNow - _glideSince > TimeSpan.FromMinutes(4))
        {
            _glide.Stop();
            if (taken && host.Pill.Quiet) host.Pill.Done("Stopped", 1);
            return;
        }
        Native.Send(Native.Mouse(_glideSideways ? 0x1000u : 0x0800u, _glideStep));
    }

    private async Task ScrollAsync(Navigation go, IntPtr front)
    {
        HideMarks(); // what they stood for is about to move
        if (go.Target == "stop")
        {
            StopGlide();
            host.Pill.Done("Stopped", 1);
            return;
        }
        await Typist.WaitForKeysUpAsync();
        if (go.Target is "top" or "bottom")
        {
            Native.Chord([Native.VK_CONTROL, go.Target == "top" ? (ushort)0x24 : (ushort)0x23]);
            host.Pill.Done(Capital(go.Target), 0.6);
            return;
        }
        // The wheel turns whatever is under the pointer, so the pointer has to be over the window.
        if (Native.GetWindowRect(front, out var r) && Native.GetCursorPos(out var at) && (at.X <= r.Left || at.X >= r.Right || at.Y <= r.Top + 90 || at.Y >= r.Bottom))
            Native.SetCursorPos((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
        if (go.Pace > 0) { StartGlide(go, front); return; }
        var sideways = go.Target is "left" or "right";
        var step = go.Target is "up" or "right" ? 120 : -120;
        for (var i = 0; i < go.Amount; i++)
        {
            Native.Send(Native.Mouse(sideways ? 0x1000u : 0x0800u, step));
            await Task.Delay(18);
        }
        // The same way twice in a row: there's a way that needn't be said over and over.
        var again = _scrolled.Direction == go.Target && DateTime.UtcNow - _scrolled.At < TimeSpan.FromSeconds(40);
        _scrolled = (go.Target, DateTime.UtcNow);
        if (again) host.Pill.Message("Say “keep going” and Dilo scrolls on by itself until you stop it. “More” does this much again.", 5);
        else host.Pill.Done(null, 0.4);
    }

    /// <summary>The window switcher Dilo opened is still up (and in front), so "next" and "select" are meant for it.</summary>
    public bool SwitcherOpen => _switcher != IntPtr.Zero && DateTime.UtcNow - _switcherAt < TimeSpan.FromMinutes(3)
        && Native.GetForegroundWindow() is var front && (front == _switcher || Native.ClassOf(front) == _switcherClass);
    private IntPtr _switcher;
    private string _switcherClass = "";
    private DateTime _switcherAt;

    /// <summary>
    /// Alt + Tab by voice. Ctrl + Alt + Tab opens the same switcher but leaves it open with no key held, so it can be
    /// walked a step at a time: "next", "back", then "select".
    /// </summary>
    private async Task<bool> SwitcherAsync(string what, int times, IntPtr front)
    {
        var pill = host.Pill;
        await Typist.WaitForKeysUpAsync();
        if (what == "switcher")
        {
            if (SwitcherOpen) { Native.Chord([(ushort)0x27]); _switcherAt = DateTime.UtcNow; return true; } // asked again: the next one
            Native.Chord([Native.VK_CONTROL, Native.VK_MENU, (ushort)0x09]);
            // Windows puts a passing window in front first ("ForegroundStaging"), then the switcher: wait for the one that stays.
            var now = front;
            var same = 0;
            for (var i = 0; i < 40 && same < 4; i++)
            {
                await Task.Delay(50);
                var seen = Native.GetForegroundWindow();
                same = seen == now && seen != front && seen != IntPtr.Zero && Native.ClassOf(seen) != "ForegroundStaging" ? same + 1 : 0;
                now = seen;
            }
            if (same < 4)
            {
                _switcher = IntPtr.Zero;
                Log.Write("switcher", "it didn't open");
                pill.Message("Windows didn't open the window switcher. Say “next window” instead.", 3.5);
                return true;
            }
            _switcher = now;
            _switcherClass = Native.ClassOf(now);
            _switcherAt = DateTime.UtcNow;
            Log.Write("switcher", "open: " + Native.ClassOf(now));
            pill.Message("Say “next” or “back”, then “select”. “Cancel” closes it.", 6);
            return true;
        }
        if (!SwitcherOpen) return false;
        _switcherAt = DateTime.UtcNow;
        ushort key = what switch { "switcher next" => 0x27, "switcher back" => 0x25, "switcher down" => 0x28, "switcher up" => 0x26, "switcher select" => 0x0D, _ => Native.VK_ESCAPE };
        for (var i = 0; i < (key is 0x0D or Native.VK_ESCAPE ? 1 : Math.Clamp(times, 1, 20)); i++)
        {
            Native.Chord([key]);
            await Task.Delay(60);
        }
        if (key is not (0x0D or Native.VK_ESCAPE)) { pill.Message("“Next”, “back”, or “select”.", 6); return true; }
        var was = _switcher;
        _switcher = IntPtr.Zero;
        for (var i = 0; i < 20 && Native.GetForegroundWindow() is var still && (still == was || Native.ClassOf(still) is var c && (c == _switcherClass || c == "ForegroundStaging")); i++) await Task.Delay(50);
        if (key == 0x0D && Desk.Windows().FirstOrDefault(w => w.Handle == Native.GetForegroundWindow()) is { } chosen) pill.Done(Short(chosen.Title), 1);
        else pill.HideNow();
        return true;
    }

    private async Task<bool> WindowAsync(string what, IntPtr front)
    {
        HideMarks();
        if (what == "next")
        {
            var next = Desk.Windows().FirstOrDefault(w => w.Handle != front);
            if (next is null || !await Desk.ShowAsync(next.Handle)) { host.Pill.Message("There's no other window.", 2); return true; }
            host.Pill.Done(Short(next.Title), 1);
            return true;
        }
        if (front == IntPtr.Zero || Desk.IsShell(front)) { host.Pill.Message("No window is in front.", 2); return true; }
        // How it was before, for "put it back". (Asking for what it already is changes nothing, and forgets nothing.)
        if (what != "close" && !(what == "maximize" && Native.IsZoomed(front)) && !(what == "minimize" && Native.IsIconic(front))) RememberPlace(front);
        if (what.StartsWith("monitor", StringComparison.Ordinal)) return ToScreen(front, what.Length > 8 ? what[8..].Trim() : "other");
        switch (what)
        {
            case "close": Native.PostMessageW(front, 0x0112, new IntPtr(0xF060), IntPtr.Zero); break; // as its X does: the app still asks to save
            case "minimize": Native.ShowWindow(front, 6); break;
            case "maximize": Native.ShowWindow(front, 3); SeeMaximized(front); break;
            default: Native.ShowWindow(front, 9); break;
        }
        host.Pill.Done(null, 0.6);
        return true;
    }

    /// <summary>The monitors, as Windows has them: its own number for each ("2" in display settings), its area, and where windows may go.</summary>
    private static List<ScreenArea> AllScreens() => System.Windows.Forms.Screen.AllScreens.Select((s, i) =>
    {
        // "\\.\DISPLAY2": the number Windows shows for it.
        var digits = new string(s.DeviceName.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
        return new ScreenArea(int.TryParse(digits, out var n) ? n : i + 1, s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height,
            s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height, s.Primary);
    }).ToList();

    /// <summary>"Move it to the other monitor": the window goes there, in the same place and shape; one that filled its screen fills the new one.</summary>
    private static ScreenArea? ScreenOf(IntPtr window)
    {
        if (window == IntPtr.Zero) return null;
        var on = System.Windows.Forms.Screen.FromHandle(window).Bounds;
        return AllScreens().FirstOrDefault(s => s.X == on.X && s.Y == on.Y);
    }

    private bool ToScreen(IntPtr window, string where, bool byHabit = false)
    {
        if (!byHabit) _settle++; // said by the person: nothing Dilo was about to do by itself gets in the way
        _didMove = false;
        var screens = AllScreens();
        if (screens.Count < 2) { if (!byHabit) host.Pill.Message("Dilo sees only one screen here.", 3); return true; }
        var on = System.Windows.Forms.Screen.FromHandle(window).Bounds;
        var from = screens.FirstOrDefault(s => s.X == on.X && s.Y == on.Y) ?? screens[0];
        if (Screens.Pick(screens, from, where) is not { } to)
        {
            if (byHabit) return true; // done by itself (the laptop is undocked, say): nothing to say
            host.Pill.Message(where switch
            {
                "left" or "right" => $"There's no screen to the {where} of this one.",
                "up" => "There's no screen above this one.",
                "down" => "There's no screen below this one.",
                "main" => "It's on your main screen already.",
                _ when int.TryParse(where, out var n) && screens.Any(s => s.Number == n) => $"It's on screen {n} already.",
                _ => $"Dilo sees {screens.Count} screens, and no screen {where}.",
            }, 3.5);
            return true;
        }
        // A window that fills its screen is moved as an ordinary window, then made to fill the new one.
        var full = Native.IsZoomed(window);
        if (full || Native.IsIconic(window)) Native.ShowWindow(window, 9);
        if (!Native.GetWindowRect(window, out var r)) { if (!byHabit) host.Pill.Message("Windows didn't let Dilo move that window.", 3); return true; }
        var (x, y, w, h) = Screens.Place((r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), from, to);
        // A window that can't be resized (a dialog, a calculator) keeps its size on a bigger or smaller screen.
        if (!CanResize(window)) (w, h) = (r.Right - r.Left, r.Bottom - r.Top);
        const uint noZOrder = 0x0004, noActivate = 0x0010;
        // Twice: across screens of different scaling, Windows resizes the window as it crosses over.
        var moved = Native.SetWindowPos(window, IntPtr.Zero, x, y, w, h, noZOrder | noActivate);
        Native.SetWindowPos(window, IntPtr.Zero, x, y, w, h, noZOrder | noActivate);
        if (full) Native.ShowWindow(window, 3);
        if (!moved) { if (!byHabit) host.Pill.Message("Windows didn't let Dilo move that window. (Dilo can't move windows of apps run as administrator.)", 5); return true; }
        _didMove = true;
        if (byHabit) return true;
        // Where this app's windows get put is remembered: after a couple of times, Dilo puts new ones there itself.
        var app = Desk.Windows().FirstOrDefault(w => w.Handle == window)?.Process ?? "";
        // Calculator, Settings and the Store all live in one Windows process: no telling them apart, so nothing is learned.
        if (app.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) app = "";
        var became = false;
        if (host.Settings.LearnHabits && app.Length > 0)
        {
            var had = host.Settings.Habits.FirstOrDefault(h => h.Kind == Habits.Screen && h.Key == Habits.Norm(app))?.Value;
            var value = to.Number + (full || had == to.Number + "|max" ? "|max" : "");
            // The same screen, now with the window full size: the same habit, grown, not a new one that undoes the old.
            var at = host.Settings.Habits.FindIndex(h => h.Kind == Habits.Screen && h.Key == Habits.Norm(app));
            if (at >= 0 && had is not null && had != value && had.Split('|')[0] == to.Number.ToString())
                host.Settings.Habits[at] = host.Settings.Habits[at] with { Value = value };
            became = Habits.See(host.Settings.Habits, Habits.Screen, app, value);
            host.SaveSettings();
            _moved = (window, app, to.Number, DateTime.UtcNow);
        }
        var told = screens.Count == 2 ? "Moved to the other screen" : $"Moved to screen {to.Number}";
        host.Pill.Done(became ? told + ". Dilo will open new ones there from now on." : told, 1.2);
        return true;
    }
    private (IntPtr Window, string App, int Screen, DateTime At) _moved;
    private int _settle;
    private bool _didMove;

    private const int GwlStyle = -16, WsThickFrame = 0x00040000, WsMaximizeBox = 0x00010000;
    private static bool CanResize(IntPtr window) => (Native.GetWindowLongW(window, GwlStyle) & WsThickFrame) != 0;
    /// <summary>An app's own main window: not a dialog or pop-up that belongs to another window, and one that can be made full size.</summary>
    private static bool IsMainWindow(IntPtr window) =>
        Native.GetWindow(window, 4) == IntPtr.Zero && (Native.GetWindowLongW(window, GwlStyle) & (WsThickFrame | WsMaximizeBox)) == (WsThickFrame | WsMaximizeBox);

    /// <summary>A window that was just moved to a screen and is now made full size: that's how this app's windows are wanted there.</summary>
    private void SeeMaximized(IntPtr window)
    {
        if (!host.Settings.LearnHabits || _moved.Window != window || DateTime.UtcNow - _moved.At > TimeSpan.FromSeconds(90)) return;
        var habits = host.Settings.Habits;
        var at = habits.FindIndex(h => h.Kind == Habits.Screen && h.Key == Habits.Norm(_moved.App) && h.Value == _moved.Screen.ToString());
        if (at < 0) return;
        habits[at] = habits[at] with { Value = _moved.Screen + "|max" };
        host.SaveSettings();
    }

    /// <summary>
    /// After Dilo opened something: when a window that wasn't there before comes to the front, and this app's windows
    /// have a screen the person always moves them to, it's put there (and made full size, if that's how they have it).
    /// </summary>
    private async Task SettleNewWindowAsync(HashSet<IntPtr> known)
    {
        var mine = ++_settle;
        try
        {
            for (var i = 0; i < 40; i++)
            {
                await Task.Delay(150);
                if (mine != _settle) return; // the person said where it goes, or something else was opened
                var front = Native.GetForegroundWindow();
                if (front == IntPtr.Zero || known.Contains(front) || Desk.IsShell(front)) continue;
                var window = Desk.Windows().FirstOrDefault(w => w.Handle == front);
                if (window is null) continue;
                // A "Save as" box, a splash screen, a reminder that popped up meanwhile: not what was opened. Left alone.
                if (!IsMainWindow(front) || window.Process.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase)) continue;
                if (Habits.For(host.Settings.Habits, Habits.Screen, window.Process) is not { } habit) continue;
                var number = habit.Split('|')[0];
                var screens = AllScreens();
                var on = System.Windows.Forms.Screen.FromHandle(front).Bounds;
                var from = screens.FirstOrDefault(s => s.X == on.X && s.Y == on.Y);
                await Task.Delay(250); // it finishes arriving
                if (mine != _settle || Native.GetForegroundWindow() != front) return;
                var there = from is not null && from.Number.ToString() == number;
                RememberPlace(front); // "put it back" undoes this too
                var moved = false;
                if (!there) { ToScreen(front, number, byHabit: true); moved = _didMove; }
                if (moved) _habitMoved = (front, window.Process);
                if ((there || moved) && habit.EndsWith("|max", StringComparison.Ordinal) && !Native.IsZoomed(front)) Native.ShowWindow(front, 3);
                if (moved) host.Pill.Done($"On screen {number}, where you put it. Say “put it back” if not.", 2.2);
                return;
            }
        }
        catch (Exception e) { Log.Write("habits", e.GetType().Name); }
    }

    // ---- Places: windows, and tabs in browser windows, by name and by account ----

    /// <summary>Somewhere to go: a window, or one tab of a browser window.</summary>
    internal sealed record Place(OpenWindow Window, BrowserTab? Tab)
    {
        public string Title => Tab?.Title is { Length: > 0 } t ? t : Window.Title;
    }

    /// <summary>What was found for a name: the places that answer to it, best first, and the one to go to.</summary>
    internal sealed record PlaceSearch(PlaceAsk Ask, IReadOnlyList<(int Rank, Place Place)> Found, Place? Pick, int PickRank, IReadOnlyList<BrowserTab> Tabs, bool NoOther);

    /// <summary>
    /// Finds what "go to …" named among the open windows and the tabs of the open browsers: "Claude" (the app or a
    /// tab), "Claude in Chrome", "the Claude app", "my work Gmail". Rank 0 is the thing itself (the app, or a tab that
    /// is that site); rank 1 only mentions it in its title.
    /// </summary>
    /// <param name="cycle">When what's in front already answers to the name, pick the next one: saying it again switches between them.</param>
    /// <param name="habits">Whether which one this person usually means may decide. Not for the send key: where messages go is set in Your keys, and never drifts.</param>
    public async Task<PlaceSearch> FindPlaceAsync(string said, bool cycle, bool habits = true)
    {
        var windows = Desk.Windows();
        var accounts = BrowserTabs.Names(host.Settings.AccountNames, windows);
        var ask = Places.Parse(said, accounts);
        var search = await FindAsync(ask, windows, cycle, null, habits);
        // "The work order" may be a window called just that, not something in the work account.
        if (search.Pick is null && ask.Account is not null && ask.Name.Length > 0) search = await FindAsync(Places.Parse(said), windows, cycle, search.Tabs, habits) is { Pick: not null } plain ? plain : search;
        return search;
    }

    /// <summary>Which of several places by one name have been shown, so that saying the name again goes round all of them, not back and forth between two.</summary>
    private (string Name, DateTime At, List<(IntPtr Window, string Tab)> Seen) _round = ("", default, []);
    private static (IntPtr, string) KeyOf(Place p) => (p.Window.Handle, p.Tab?.Title ?? "");

    private async Task<PlaceSearch> FindAsync(PlaceAsk ask, List<OpenWindow> windows, bool cycle, IReadOnlyList<BrowserTab>? read, bool habits = true)
    {
        var front = Native.GetForegroundWindow();
        var found = new List<(int Rank, int Order, Place Place)>();
        var name = ask.Name;
        if (name.Length > 0 && ask.Where != PlaceKind.Web)
        {
            if (name is "browser" or "web browser" or "internet" or "web") found.AddRange(windows.Select((w, i) => (w, i)).Where(x => Desk.IsBrowser(x.w)).Select(x => (0, x.i, new Place(x.w, null))));
            else
            {
                var apps = windows.Select(w => new Named(w.App)).ToList();
                foreach (var n in Desk.Names(name))
                {
                    var m = NameMatch.Find(n, apps, soundAlikes: false);
                    if (m.Indexes.Count == 0) continue;
                    found.AddRange(m.Indexes.Select(i => (0, i, new Place(windows[i], null))));
                    break;
                }
            }
        }
        // The browser itself was named ("Chrome"): its windows, not tabs that mention it.
        var browserNamed = found.Any(f => Desk.IsBrowser(f.Place.Window));
        // The app is open and isn't the one in front: that's where to go, without asking the browsers anything.
        // Which one this person means by the name, when it's been plain before ("Claude" is the tab in my own account).
        var usual = habits && host.Settings.LearnHabits && ask is { Where: PlaceKind.Any, Account: null, Other: false } && name.Length > 0 ? Habits.For(host.Settings.Habits, Habits.Place, name) : null;
        var quick = ask is { Where: PlaceKind.Any, Account: null, Other: false } && found.Count > 0 && (!cycle || found[0].Place.Window.Handle != front)
            && usual is null or "app";
        var tabs = read ?? [];
        if (ask.Where != PlaceKind.App && !browserNamed && !quick && windows.Any(Desk.IsBrowser))
        {
            if (read is null) tabs = await BrowserTabs.ReadAsync(windows);
            var profile = ask.Account is { } key ? BrowserTabs.Profiles().FirstOrDefault(p => p.Key == key) : null;
            foreach (var tab in tabs)
            {
                // Its window is that account's; or (two accounts signed in to one window) the page says whose it is.
                if (ask.Account is { } account && tab.Account != account
                    && !(profile is { Email.Length: > 3 } && tab.Account.Length == 0 && tab.Title.Contains(profile.Email, StringComparison.OrdinalIgnoreCase))) continue;
                int rank;
                if (name.Length == 0) { if (!tab.Active) continue; rank = 0; }
                else
                {
                    rank = Desk.Names(name).Select(n => Places.TabRank(n, tab.Title)).Where(r => r >= 0).DefaultIfEmpty(-1).Min();
                    if (rank < 0) continue;
                }
                found.Add((rank, windows.IndexOf(tab.Window) + (tab.Active ? 0 : 100), new Place(tab.Window, tab)));
            }
        }
        if (name.Length > 0 && ask.Where != PlaceKind.Web && ask.Account is null)
        {
            // A window that has the name in its title (a document, a folder), where no app goes by it.
            var others = windows.Select((w, i) => (w, i)).Where(x => !Desk.IsBrowser(x.w) && found.All(f => f.Place.Window.Handle != x.w.Handle)).ToList();
            foreach (var n in Desk.Names(name))
            {
                var m = NameMatch.Find(n, others.Select(x => new Named(x.w.Title)).ToList(), soundAlikes: false);
                if (m.Indexes.Count == 0) continue;
                found.AddRange(m.Indexes.Select(i => (1, others[i].i, new Place(others[i].w, null))));
                break;
            }
            // Among the few apps that are open, a near-miss is enough when it points at one app only.
            if (found.Count == 0 && NameMatch.Find(name, windows.Select(w => new Named(w.App)).ToList()) is { Indexes.Count: > 0 } near
                && near.Indexes.Select(i => windows[i].App).Distinct().Count() == 1)
                found.Add((1, near.Indexes[0], new Place(windows[near.Indexes[0]], null)));
        }
        var ordered = found.OrderBy(f => f.Rank).ThenBy(f => usual is not null && Is(f.Place, usual) ? 0 : 1).ThenBy(f => f.Order).Select(f => (f.Rank, f.Place)).ToList();
        if (ordered.Count == 0) return new PlaceSearch(ask, ordered, null, -1, tabs, false);

        bool InFront((int Rank, Place Place) f) => f.Place.Window.Handle == front && (f.Place.Tab is null || f.Place.Tab.Active);
        var pick = ordered[0];
        var noOther = false;
        if (cycle || ask.Other)
        {
            // Already there: the next one that's just as much "it". Saying the name again switches between them.
            var here = ordered.FindIndex(InFront);
            // What's in front only mentions the name (a video about Claude) while the thing itself is open elsewhere: go there.
            if (here >= 0 && ordered[here].Rank > ordered[0].Rank) here = -1;
            var same = here < 0 ? [] : ordered.Where(f => f.Rank == ordered[here].Rank).ToList();
            if (here >= 0 && same.Count > 1)
            {
                // Windows keeps the one just left right behind the one in front, so "the next" would only ever swap two:
                // the ones already shown are remembered, and the next is one that hasn't been.
                if (_round.Name != name || DateTime.UtcNow - _round.At > TimeSpan.FromMinutes(2)) _round = (name, default, []);
                var seen = _round.Seen;
                if (!seen.Contains(KeyOf(ordered[here].Place))) seen.Add(KeyOf(ordered[here].Place));
                var next = same.FindIndex(f => !seen.Contains(KeyOf(f.Place)));
                if (next < 0)
                {
                    // All shown: round again, starting with the one shown longest ago.
                    var first = same.Where(f => KeyOf(f.Place) != KeyOf(ordered[here].Place)).OrderBy(f => seen.IndexOf(KeyOf(f.Place))).First();
                    seen.Clear();
                    seen.Add(KeyOf(ordered[here].Place));
                    pick = first;
                }
                else pick = same[next];
                _round = (name, DateTime.UtcNow, seen);
            }
            else if (here >= 0) { pick = ordered[here]; noOther = ask.Other; }
            else if (ask.Other && ordered.Count > 1 && ordered[1].Rank == ordered[0].Rank) pick = ordered[1];
        }
        return new PlaceSearch(ask, ordered, pick.Place, pick.Rank, tabs, noOther);
    }

    /// <summary>What kind of place it is, as habits remember it: the app, or a browser tab in an account.</summary>
    private static string KindOf(Place place) => place.Tab is null ? "app" : "tab:" + place.Tab.Account;
    private static bool Is(Place place, string kind) => kind == "app" ? place.Tab is null : place.Tab is { } tab && (kind == "tab:" || kind == "tab:" + tab.Account);

    /// <summary>
    /// Noticed each time the person ends up somewhere by name. Saying which one ("Claude in Chrome") counts once; being
    /// taken to one and at once asking for the other counts double, against the one Dilo picked. (Going back and forth
    /// between the two later on is just working, and teaches nothing.)
    /// </summary>
    private void SeePlace(PlaceAsk ask, Place place)
    {
        if (!host.Settings.LearnHabits || ask.Name.Length == 0) return;
        var kind = KindOf(place);
        var plain = ask is { Where: PlaceKind.Any, Account: null };
        var corrected = _went.Name == ask.Name && _went.Kind != kind && DateTime.UtcNow - _went.At < TimeSpan.FromSeconds(10);
        _went = (ask.Name, kind, DateTime.UtcNow);
        if (plain && !corrected) return; // taken where Dilo chose, and nothing said against it yet
        Habits.See(host.Settings.Habits, Habits.Place, ask.Name, kind, corrected ? 2 : 1);
        host.SaveSettings();
    }
    private (string Name, string Kind, DateTime At) _went;

    /// <summary>Brings a place to the front: its window, and its tab if it's one.</summary>
    public async Task<bool> ShowPlaceAsync(Place place) =>
        place.Tab is { } tab ? await BrowserTabs.ShowAsync(tab) : await Desk.ShowAsync(place.Window.Handle);

    private string AccountSays(string? key) =>
        key is null ? "" : host.Settings.AccountNames.GetValueOrDefault(key) is { Length: > 0 } nick ? nick.Split(',')[0].Trim()
            : BrowserTabs.Profiles().FirstOrDefault(p => p.Key == key)?.Name ?? "";

    /// <summary>"Go to X": something open by that name (a window, an app, a browser tab), then an app to start, then a well-known site, then something called X in this window.</summary>
    private async Task<bool> GoAsync(Navigation go, bool orType)
    {
        // "Open Chrome on the other monitor": there first, then across.
        if (!orType && OnAScreen().Match(go.Target) is { Success: true } on && on.Index > 0 && AllScreens().Count > 1)
        {
            var where = on.Groups["w"].Value switch
            {
                "second" or "2nd" or "two" => "2", "third" or "3rd" or "three" => "3", "first" or "1st" or "one" => "1",
                "primary" or "laptop" or "big" => "main", "next" or "another" => "other", var w => w,
            };
            var was = Native.GetForegroundWindow();
            var open = Desk.Windows();
            var had = open.Select(w => w.Handle).ToHashSet();
            var named = go.Target[..on.Index].Trim();
            // "A new Chrome window on the left monitor": the new window, then across.
            if (go.New is null && NavigationParser.Parse((go.Opens ? "open " : "go to ") + named, handsFree: true) is { Kind: NavKind.Go, New: not null } anew)
                go = go with { New = anew.New, Target = anew.Target + go.Target[on.Index..] };
            named = go.Target[..(go.Target.Length - (on.Length))].Trim();
            // "Go to Chrome on the second monitor", with a Chrome window there already: that's the one meant. Nothing is moved.
            if (go.New is null && !go.Opens && ScreenOf(was) is { } mine && Screens.Pick(AllScreens(), mine, where) is { } wanted
                && open.Where(w => w.Handle != was && ScreenOf(w.Handle)?.Number == wanted.Number).ToList() is { Count: > 0 } there
                && Desk.Find(AppWords(named), there, near: false) is { } onIt)
            {
                HideMarks();
                if (await Desk.ShowAsync(onIt.Handle)) host.Pill.Done(Short(onIt.Title), 1.2);
                else { host.Pill.Message("Windows didn't let Dilo bring that window forward.", 3); Stopped = true; }
                return true;
            }
            // What's asked for may be the very window in front ("put Chrome on the other screen", from Chrome).
            var already = go.New is null && Desk.Find(AppWords(named), open, near: false)?.Handle == was;
            if (!await GoToAsync(go with { Target = named }, orType)) return false;
            if (Stopped) return true;
            // The window that was asked for: one that comes to the front now. An app being started can take seconds, and
            // the window that happens to be in front meanwhile is not it.
            var front = IntPtr.Zero;
            for (var i = 0; i < 40 && front == IntPtr.Zero; i++)
            {
                await Task.Delay(150);
                var now = Native.GetForegroundWindow();
                if (now == IntPtr.Zero || Desk.IsShell(now)) continue;
                if (now != was) { if (had.Contains(now) || IsMainWindow(now)) front = now; } // not a splash screen
                else if (i >= 5 && already) front = now;
            }
            if (front != IntPtr.Zero) ToScreen(front, where);
            else host.Pill.Message("Dilo didn't see that window come up, so nothing was moved.", 3.5);
            return true;
        }
        // Where this person puts an app's windows: a window that's new after this goes there by itself.
        var known = host.Settings.LearnHabits && (go.Opens || go.New is not null) && host.Settings.Habits.Any(h => h.Kind == Habits.Screen) && AllScreens().Count > 1
            ? Desk.Windows().Select(w => w.Handle).ToHashSet() : null;
        var went = await GoToAsync(go, orType);
        if (went && known is not null) _ = SettleNewWindowAsync(known);
        return went;
    }

    [System.Text.RegularExpressions.GeneratedRegex(@" (?:on|onto|in|to|over (?:on|to)) (?:the |my )?(?<w>other|next|another|left|right|main|primary|laptop|big|second|2nd|third|3rd|first|1st|one|two|three)(?: (?:hand|side))? (?:monitor|screen|display)$")]
    private static partial System.Text.RegularExpressions.Regex OnAScreen();

    private async Task<bool> GoToAsync(Navigation go, bool orType)
    {
        var said = go.Target;
        if (go.New is { } fresh) return await NewAsync(said, fresh);
        var search = await FindPlaceAsync(said, cycle: true);
        var ask = search.Ask;
        var name = ask.Name.Length > 0 ? ask.Name : said;
        var whose = AccountSays(ask.Account);
        async Task<bool> ThereAsync(Place place)
        {
            HideMarks();
            if (search.NoOther) { host.Pill.Message($"That's the only {Capital(name)} open.", 3); return true; }
            if (await ShowPlaceAsync(place)) { SeePlace(ask, place); host.Pill.Done(Short(place.Title) + (place.Tab is { Account.Length: > 0 } t && AccountSays(t.Account) is { Length: > 0 } a ? " · " + a : ""), 1.2); return true; }
            host.Pill.Message(place.Tab is null ? "Windows didn't let Dilo bring that window forward." : "The browser didn't let Dilo show that tab.", 3);
            Stopped = true;
            return true;
        }
        // The thing itself is open: the app's window, or a tab that is that site.
        if (search is { Pick: { } best, PickRank: 0 }) return await ThereAsync(best);
        // While writing, only "open …" starts an app: "go to the store" isn't Microsoft Store.
        var mayOpen = go.Opens || !orType;
        // "Company Portal", "WhatsApp Business", "Work Folders": an app by the whole name comes before "Portal, in my
        // company account". (Only an app whose name is, or starts with, every word said.)
        if (ask.Account is not null && search.Pick is null && mayOpen && Places.Parse(said).Name is { Length: > 0 } whole
            && await Desk.OpenAppAsync(whole, exactly: true) is { } byName)
        {
            HideMarks();
            host.Pill.Done("Opening " + byName, 1.5);
            await WaitForWindowAsync(whole);
            return true;
        }
        if (ask.Where != PlaceKind.Web && mayOpen && await Desk.OpenAppAsync(name, exactly: true) is { } started)
        {
            HideMarks();
            host.Pill.Done("Opening " + started, 1.5);
            await WaitForWindowAsync(name);
            return true;
        }
        // Something open that has the name in its title.
        if (search.Pick is { } mention) return await ThereAsync(mention);
        if (ask.Where != PlaceKind.Web && mayOpen && await OpenAppAsync(name) is { } app)
        {
            HideMarks();
            host.Pill.Done("Opening " + app, 1.5);
            await WaitForWindowAsync(name);
            return true;
        }
        // Not open anywhere: its website, in the account that was named.
        var profile = ask.Account is { } key ? BrowserTabs.Profiles().FirstOrDefault(p => p.Key == key) : null;
        if (ask.Name.Length == 0 && profile is not null)
        {
            HideMarks();
            if (BrowserTabs.Open(profile, null)) host.Pill.Done("Opening " + Capital(whose), 1.5);
            else host.Pill.Message("Dilo couldn't start that browser.", 3);
            return true;
        }
        if (Desk.KnownSite(name) is { } known)
        {
            HideMarks();
            if (profile is null || !BrowserTabs.Open(profile, "https://" + known)) Desk.OpenPage("https://" + known);
            host.Pill.Done(Capital(name) + (whose.Length > 0 ? " · " + whose : ""), 1.2);
            return true;
        }
        if (ask.Account is not null || ask.Where == PlaceKind.Web)
        {
            _missedPlace = whose.Length > 0 ? $"“{Capital(name)}” isn't open in your {whose} account." : $"“{Capital(name)}” isn't open in a browser tab.";
            if (!orType && !_silent) { host.Pill.Message(_missedPlace, 4); return true; }
            return false;
        }
        return await ClickNamedAsync(said, NavKind.Click, Native.GetForegroundWindow(), onlySure: true, startsOnly: orType) != Found.No;
    }
    private string? _missedPlace;

    /// <summary>"Open a new X window": a new window (or tab) of X if it's open, else X itself, else its website.</summary>
    private async Task<bool> NewAsync(string said, string fresh)
    {
        HideMarks();
        // "A new tab in my work account", "a new personal Chrome window": that account's browser.
        var ask = Places.Parse(said, BrowserTabs.Names(host.Settings.AccountNames));
        if (ask.Account is { } key && BrowserTabs.Profiles().FirstOrDefault(p => p.Key == key) is { } profile && fresh != "chat")
        {
            var home = ask.Name.Length > 0 ? Desk.KnownSite(ask.Name) : null;
            if ((ask.Name.Length == 0 || home is not null) && BrowserTabs.Open(profile, home is null ? (fresh == "tab" ? "https://www.google.com" : null) : "https://" + home, newWindow: fresh == "window"))
            {
                host.Pill.Done($"New {AccountSays(key)} {fresh}", 1.4);
                return true;
            }
        }
        var name = AppWords(said);
        var open = Desk.Find(name, Desk.Windows(), byAppOnly: true);
        // "A new YouTube tab" is a tab in the browser, whatever else is open.
        if (fresh == "tab" && (open is null || !Desk.IsBrowser(open)) && Desk.KnownSite(name) is { } page)
        {
            Desk.OpenPage("https://" + page);
            host.Pill.Done(Capital(name), 1.2);
            return true;
        }
        if (open is not null)
        {
            if (!await Desk.ShowAsync(open.Handle)) { host.Pill.Message("Windows didn't let Dilo bring that window forward.", 3); return true; }
            await Task.Delay(200);
            // A new chat: its own button if the app shows one.
            // (Clicked, or it asked which of several: either way the keys below aren't pressed on top.)
            if (fresh == "chat" && await ClickNamedAsync("new chat", NavKind.Click, open.Handle) != Found.No) return true;
            // What nearly every app uses for a new window, document or chat, and for a new tab.
            await Typist.WaitForKeysUpAsync();
            Native.Chord([Native.VK_CONTROL, fresh == "tab" ? 'T' : 'N']);
            host.Pill.Done($"New {open.App} {fresh}", 1.4);
            return true;
        }
        if (await OpenAppAsync(name) is { } app)
        {
            host.Pill.Done("Opening " + app, 1.5);
            await WaitForWindowAsync(name);
            return true;
        }
        if (Desk.KnownSite(name) is not { } site) return false;
        Desk.OpenPage("https://" + site + (fresh == "chat" && site == "claude.ai" ? "/new" : ""), newWindow: fresh == "window");
        host.Pill.Done(Capital(name), 1.2);
        return true;
    }

    private static async Task<string?> OpenAppAsync(string name)
    {
        try { return await Desk.OpenAppAsync(name); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Log.Write("open", e); return null; }
    }

    private static async Task WaitForWindowAsync(string name)
    {
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(250);
            if (Desk.Find(name, Desk.Windows()) is not { } w) continue;
            if (Native.GetForegroundWindow() != w.Handle) await Desk.ShowAsync(w.Handle);
            return;
        }
    }

    private static string AppWords(string said)
    {
        foreach (var end in new[] { " app", " window", " application", " program", " website", " site", " page" })
            if (said.EndsWith(end, StringComparison.Ordinal) && said.Length > end.Length) return said[..^end.Length];
        return said;
    }

    /// <summary>"Go to the X chat": X in this window's list, or in another open window's; then the cursor goes to its message box.</summary>
    private async Task<bool> ChatAsync(string said)
    {
        var front = Native.GetForegroundWindow();
        var found = await ClickNamedAsync(said, NavKind.Click, front, onlySure: true, near: true);
        if (found == Found.No)
        {
            foreach (var other in Desk.Windows().Where(w => w.Handle != front && !Native.IsIconic(w.Handle)).Take(4))
            {
                var things = await ScreenReader.ReadAsync(other.Handle, onlyThis: true, seconds: 3);
                var m = NameMatch.Find(said, things.Select(t => t.Named).ToList(), soundAlikes: false);
                if (m is not { Sure: true, Indexes.Count: > 0 } || !await Desk.ShowAsync(other.Handle)) continue;
                found = await ClickNamedAsync(said, NavKind.Click, other.Handle, onlySure: true);
                if (found != Found.No) break;
            }
        }
        if (found == Found.No && Desk.Find(said, Desk.Windows()) is { } window && await Desk.ShowAsync(window.Handle)) found = Found.Clicked;
        // Several sound like it, or it's only words on the page: number them and ask.
        if (found == Found.No && !_careful) found = await ClickNamedAsync(said, NavKind.Click, front);
        if (found == Found.No) return false;
        if (found == Found.Clicked)
        {
            await Task.Delay(900); // the chat opens
            await FocusMessageBoxAsync();
            host.Pill.Done(Capital(said), 1.2);
        }
        return true;
    }

    /// <summary>
    /// Opens the named chat in this window and nowhere else (for the send key: a message must not end up in another
    /// app that happens to show the same name). True when that chat is open.
    /// </summary>
    public async Task<bool> OpenChatHereAsync(string said, IntPtr window)
    {
        _silent = true;
        _careful = true;
        var things = await ScreenReader.ReadAsync(window);
        var match = NameMatch.Find(said, things.Select(t => t.Named).ToList());
        // Not in a list to pick from: it may still be the one that's open, when the window is named after it. (With a
        // list, the list is believed: a title can still say the name of a chat that was left.)
        if (match.Indexes.Count == 0) return NameMatch.Find(said, [new Named(Native.TitleOf(window))], soundAlikes: false) is { Sure: true, Indexes.Count: > 0 };
        if (!match.Sure && match.Indexes.Count > 1) return false;
        // Its name can be there twice once it's open (in the list, and above the messages): the one in the list is
        // the one to press, and lists are at the side.
        var choice = match.Indexes.Select(i => things[i]).OrderBy(t => t.Named.OnScreen ? 0 : 1).ThenBy(t => t.Area.X).ThenBy(t => t.Area.Y).First();
        var at = choice.Named.OnScreen ? choice.Area : await ScreenReader.RevealAsync(choice);
        if (at is not { } area || Native.GetForegroundWindow() != window) return false;
        await ClickAtAsync(Middle(area), NavKind.Click);
        await Task.Delay(900); // the chat opens
        return Native.GetForegroundWindow() == window;
    }

    /// <summary>Puts the cursor in the box to write in: the lowest one in the window, where chats have it. False if there's none.</summary>
    public async Task<bool> FocusMessageBoxAsync()
    {
        var window = Native.GetForegroundWindow();
        var boxes = (await ScreenReader.ReadAsync(window)).Where(t => t.Named is { OnScreen: true, Kind: "box" } && t.Area.Width > 80).ToList();
        if (boxes.Count == 0) return false;
        var box = boxes.OrderByDescending(b => b.Area.Bottom).ThenByDescending(b => b.Area.Width).First();
        await ClickAtAsync(Middle(box.Area), NavKind.Click);
        await Task.Delay(120);
        return true;
    }

    /// <summary>"…and type hello": types it once the first part is done.</summary>
    private async Task<bool> ThenTypeAsync(Navigation go)
    {
        if (go.ThenType is not { Length: > 0 } words) return true;
        if (MarksShown) { _pending = go; return true; } // "which one?" was asked: it's typed once they've said
        await Task.Delay(500);
        await host.Dictation.WriteAsync(words, go.ThenEnter);
        return true;
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    private static string Short(string s) => s.ReplaceLineEndings(" ") is var one && one.Length > 40 ? one[..39].TrimEnd() + "…" : one;
}
