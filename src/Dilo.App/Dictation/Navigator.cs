using System.Windows;
using Dilo.App.Platform;
using Dilo.App.Views;
using Dilo.Core.Text;

namespace Dilo.App.Dictation;

/// <summary>
/// Gets around the PC by voice: clicks what's named in the window in front, scrolls, switches windows, opens apps
/// and pages. It uses the real mouse and keyboard, so it works in every app that lets itself be used.
/// </summary>
internal sealed class Navigator(DiloHost host)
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
    public async Task<bool> RunAsync(Navigation go, bool orType, bool silent = false)
    {
        _silent = silent;
        _careful = orType;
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
                if (await GoAsync(go, orType)) return await ThenTypeAsync(go);
                break;
            case NavKind.Chat:
                if (await ChatAsync(go.Target)) return await ThenTypeAsync(go);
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
                (_marks ??= new Marks()).ShowAreas(_areas.Select(Around).ToList());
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
                if (Desk.Find(AppWords(of), Desk.Windows()) is not { } named) return NotFound(of, orType);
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
        if (everything || things.Count <= MostAtOnce)
        {
            SetNumbers(things, NavKind.Click, window);
            host.Pill.Message("Say a number to click it.", 2.5);
            return true;
        }
        // Too many to scan: a few big areas first, then the numbers in the one that's picked.
        var groups = Dilo.Core.Text.Areas.Split(things.Select(t => ScreenReader.BoxOf(t.Area)).ToList(), MostInAnArea);
        HideMarks();
        _areas = groups.Select(g => (IReadOnlyList<Clickable>)g.Select(i => things[i]).OrderBy(t => Math.Round(t.Area.Y / 12)).ThenBy(t => t.Area.X).ToList()).ToList();
        _markedWindow = window;
        (_marks ??= new Marks()).ShowAreas(_areas.Select(Around).ToList());
        Watch(window);
        host.Pill.Message($"{things.Count} things here. Say an area's number to see its numbers.", 4);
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
        (_marks ??= new Marks()).ShowNumbers(things.Select(t => t.Area).ToList(), within);
        Watch(window);
    }

    private void SetGrid(Rect area, IntPtr window)
    {
        _numbered = [];
        _numberedFor = NavKind.Click;
        _grid = area;
        _markedWindow = window;
        (_marks ??= new Marks()).ShowGrid(area);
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
        switch (what)
        {
            case "close": Native.PostMessageW(front, 0x0112, new IntPtr(0xF060), IntPtr.Zero); break; // as its X does: the app still asks to save
            case "minimize": Native.ShowWindow(front, 6); break;
            case "maximize": Native.ShowWindow(front, 3); break;
            default: Native.ShowWindow(front, 9); break;
        }
        host.Pill.Done(null, 0.6);
        return true;
    }

    /// <summary>"Go to X": an open window, then an app, then a well-known site, then something called X in this window.</summary>
    private async Task<bool> GoAsync(Navigation go, bool orType)
    {
        var said = go.Target;
        var name = AppWords(said);
        if (go.New is { } fresh) return await NewAsync(name, fresh);
        // The app's own window; then the app itself ("open Excel" isn't the mail whose subject says Excel); then a window by its title.
        var windows = Desk.Windows();
        var window = Desk.Find(name, windows, byAppOnly: true);
        // While writing, only "open …" starts an app: "go to the store" isn't Microsoft Store.
        var mayOpen = go.Opens || !orType;
        if (window is null && mayOpen && await Desk.OpenAppAsync(name, exactly: true) is { } started)
        {
            HideMarks();
            host.Pill.Done("Opening " + started, 1.5);
            await WaitForWindowAsync(name);
            return true;
        }
        if ((window ?? Desk.Find(name, windows)) is { } found)
        {
            window = found;
            HideMarks();
            if (await Desk.ShowAsync(window.Handle)) { host.Pill.Done(Short(window.Title), 1.2); return true; }
            host.Pill.Message("Windows didn't let Dilo bring that window forward.", 3);
            return true;
        }
        if (mayOpen && await OpenAppAsync(name) is { } app)
        {
            HideMarks();
            host.Pill.Done("Opening " + app, 1.5);
            await WaitForWindowAsync(name);
            return true;
        }
        if (Desk.KnownSite(name) is { } known)
        {
            Desk.OpenPage("https://" + known);
            host.Pill.Done(Capital(name), 1.2);
            return true;
        }
        return await ClickNamedAsync(said, NavKind.Click, Native.GetForegroundWindow(), onlySure: true, startsOnly: orType) != Found.No;
    }

    /// <summary>"Open a new X window": a new window (or tab) of X if it's open, else X itself, else its website.</summary>
    private async Task<bool> NewAsync(string name, string fresh)
    {
        HideMarks();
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
            if (fresh == "chat" && await ClickNamedAsync("new chat", NavKind.Click, open.Handle) == Found.Clicked) return true;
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
        // It's the one already open: its name is the window's title.
        if (NameMatch.Find(said, [new Named(Native.TitleOf(window))], soundAlikes: false) is { Sure: true, Indexes.Count: > 0 }) return true;
        var things = await ScreenReader.ReadAsync(window);
        var match = NameMatch.Find(said, things.Select(t => t.Named).ToList());
        if (match.Indexes.Count == 0 || !match.Sure && match.Indexes.Count > 1) return false;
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
