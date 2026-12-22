using System.Windows;
using System.Windows.Automation;
using Dilo.Core.Text;
using Condition = System.Windows.Automation.Condition;

namespace Dilo.App.Platform;

/// <summary>Something that can be clicked: its name, what it is, and where (in screen pixels).</summary>
internal sealed record Clickable(Named Named, Rect Area, AutomationElement? Element = null);

/// <summary>
/// Finds everything that can be clicked in a window, through Windows' accessibility interface, the way a screen
/// reader does. It works in browsers (the page's links, buttons and boxes), Office, chat apps, Windows itself…
/// Slow apps are given a few seconds, on a thread of their own, so Dilo never hangs with them.
/// </summary>
internal static class ScreenReader
{
    private static readonly (ControlType Type, string Kind)[] Kinds =
    [
        (ControlType.Button, "button"), (ControlType.SplitButton, "button"), (ControlType.Hyperlink, "link"), (ControlType.Edit, "box"),
        (ControlType.ComboBox, "box"), (ControlType.CheckBox, "checkbox"), (ControlType.RadioButton, "option"), (ControlType.TabItem, "tab"),
        (ControlType.MenuItem, "menu"), (ControlType.TreeItem, "item"), (ControlType.Slider, "slider"),
    ];

    /// <summary>The window in front and what it has opened over itself (menus, drop-downs).</summary>
    private static List<IntPtr> Roots(IntPtr front)
    {
        var roots = new List<IntPtr> { front };
        Native.GetWindowThreadProcessId(front, out var pid);
        Native.EnumWindows((h, _) =>
        {
            if (h == front || !Native.IsWindowVisible(h)) return true;
            Native.GetWindowThreadProcessId(h, out var other);
            var style = Native.GetWindowLongW(h, Native.GWL_EXSTYLE);
            if ((style & Native.WS_EX_TRANSPARENT) != 0) return true; // Dilo's own numbers, and other see-through layers
            var name = Native.ClassOf(h);
            // Menus and drop-downs are windows of their own.
            if (name == "#32768" || other == pid && (Native.GetWindow(h, 4) == front || name.Contains("Popup", StringComparison.OrdinalIgnoreCase))) roots.Add(h);
            return true;
        }, IntPtr.Zero);
        return roots;
    }

    /// <summary>Everything clickable in the window, or (with <paramref name="words"/>) every piece of text and picture with a name.</summary>
    public static async Task<IReadOnlyList<Clickable>> ReadAsync(IntPtr window, bool words = false, bool onlyThis = false, double seconds = 6)
    {
        if (window == IntPtr.Zero) return [];
        var done = new TaskCompletionSource<IReadOnlyList<Clickable>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var found = Collect(window, words, onlyThis);
                // Browsers only build their page's list once someone asks for it: the first answer can be the frame alone.
                for (var i = 0; i < 4 && IsBrowserLike(window) && !found.Any(f => f.InPage); i++)
                {
                    Thread.Sleep(350);
                    found = Collect(window, words, onlyThis);
                }
                done.TrySetResult(Tidy(found.Select(f => f.Thing).ToList(), wrappers: !words));
            }
            catch (Exception e)
            {
                Log.Write("screen", e.GetType().Name + ": " + e.Message);
                done.TrySetResult([]);
            }
        }) { IsBackground = true, Name = "Dilo screen" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        try { return await done.Task.WaitAsync(TimeSpan.FromSeconds(seconds)); }
        catch (TimeoutException) { Log.Write("screen", "the window took too long to answer"); return []; }
    }

    /// <summary>Chrome, Edge, and apps built on them (Slack, Teams, Claude, VS Code…); Firefox.</summary>
    private static bool IsBrowserLike(IntPtr h) => Native.ClassOf(h) is var c && (c.StartsWith("Chrome_WidgetWin", StringComparison.Ordinal) || c == "MozillaWindowClass");

    private static List<(Clickable Thing, bool InPage)> Collect(IntPtr window, bool words, bool onlyThis)
    {
        var result = new List<(Clickable, bool)>();
        Condition wanted;
        if (words)
            wanted = new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Image),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.DataItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Group));
        else
        {
            var any = Kinds.Select(k => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, k.Type)).ToList();
            // Anything else that says it can be pressed, picked or opened (rows, tiles, icons, clickable areas of a page).
            any.Add(new PropertyCondition(AutomationElement.IsInvokePatternAvailableProperty, true));
            any.Add(new PropertyCondition(AutomationElement.IsSelectionItemPatternAvailableProperty, true));
            any.Add(new PropertyCondition(AutomationElement.IsTogglePatternAvailableProperty, true));
            wanted = new AndCondition(new PropertyCondition(AutomationElement.IsEnabledProperty, true), new OrCondition(any.ToArray()));
        }
        var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.Full, TreeScope = TreeScope.Element };
        foreach (var p in new[] { AutomationElement.NameProperty, AutomationElement.HelpTextProperty, AutomationElement.ControlTypeProperty,
                     AutomationElement.BoundingRectangleProperty, AutomationElement.IsOffscreenProperty, AutomationElement.FrameworkIdProperty })
            cache.Add(p);

        foreach (var root in onlyThis ? [window] : Roots(window))
        {
            if (!Native.GetWindowRect(root, out var r)) continue;
            var frame = new Rect(r.Left, r.Top, Math.Max(0, r.Right - r.Left), Math.Max(0, r.Bottom - r.Top));
            AutomationElementCollection all;
            using (cache.Activate())
            {
                try { all = AutomationElement.FromHandle(root).FindAll(TreeScope.Descendants, wanted); }
                catch (Exception e) when (e is ElementNotAvailableException or System.Runtime.InteropServices.COMException or ArgumentException) { continue; }
            }
            // The page itself, to tell a browser's own buttons from the page's.
            Rect? page = null;
            if (IsBrowserLike(root))
                try
                {
                    var doc = AutomationElement.FromHandle(root).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
                    if (doc is not null) page = doc.Current.BoundingRectangle;
                }
                catch (Exception e) when (e is ElementNotAvailableException or System.Runtime.InteropServices.COMException) { }

            foreach (AutomationElement e in all)
            {
                try
                {
                    var c = e.Cached;
                    var name = c.Name is { Length: > 0 } n ? n : c.HelpText ?? "";
                    var area = c.BoundingRectangle;
                    var seen = !c.IsOffscreen && !area.IsEmpty && area.Width >= 3 && area.Height >= 3;
                    if (seen) { area.Intersect(frame); seen = !area.IsEmpty && area.Width >= 3 && area.Height >= 3; }
                    // A link half scrolled under the browser's toolbar: only the part on the page can be clicked, and its
                    // middle is where the click goes (not on the toolbar above it).
                    if (seen && page is { IsEmpty: false } on && area.IntersectsWith(on))
                    {
                        var part = area;
                        part.Intersect(on);
                        if (part.Width >= 3 && part.Height >= 3) area = part;
                    }
                    if (!seen && name.Length == 0) continue;
                    var kind = Kinds.FirstOrDefault(k => k.Type == c.ControlType).Kind ?? "item";
                    var inPage = page is { } p && !area.IsEmpty && p.Contains(new Point(area.X + area.Width / 2, area.Y + area.Height / 2));
                    result.Add((new Clickable(new Named(name.Length > 200 ? name[..200] : name, kind, seen), area, e), inPage));
                }
                catch (Exception x) when (x is ElementNotAvailableException or InvalidOperationException) { }
            }
        }
        return result;
    }

    /// <summary>One entry where a link, its picture and its text all sit on the same spot; in reading order.</summary>
    private static IReadOnlyList<Clickable> Tidy(List<Clickable> all, bool wrappers)
    {
        var kept = new List<Clickable>();
        foreach (var c in all)
        {
            if (!c.Named.OnScreen) { kept.Add(c); continue; }
            var twin = kept.FindIndex(k => k.Named.OnScreen && Math.Abs(k.Area.X - c.Area.X) < 6 && Math.Abs(k.Area.Y - c.Area.Y) < 6
                && Math.Abs(k.Area.Right - c.Area.Right) < 6 && Math.Abs(k.Area.Bottom - c.Area.Bottom) < 6);
            if (twin < 0) kept.Add(c);
            else if (kept[twin].Named.Name.Length == 0) kept[twin] = c;
        }
        if (wrappers)
        {
            // A row and the link that fills it are one thing to click: one number.
            var seen = kept.Where(c => c.Named.OnScreen).ToList();
            var distinct = Areas.Distinct(seen.Select(c => (BoxOf(c.Area), c.Named)).ToList()).Select(i => seen[i]).ToHashSet();
            kept.RemoveAll(c => c.Named.OnScreen && !distinct.Contains(c));
        }
        return kept.OrderBy(c => c.Named.OnScreen ? 0 : 1).ThenBy(c => Math.Round(c.Area.Y / 12)).ThenBy(c => c.Area.X).ToList();
    }

    public static Box BoxOf(Rect r) => new(r.X, r.Y, r.Width, r.Height);

    /// <summary>Scrolls something into sight and says where it is now.</summary>
    public static Task<Rect?> RevealAsync(Clickable thing) => Task.Run<Rect?>(() =>
    {
        try
        {
            if (thing.Element is not { } e) return null;
            if (e.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var p)) ((ScrollItemPattern)p).ScrollIntoView();
            else e.SetFocus();
            Thread.Sleep(350);
            var now = e.Current;
            return now.IsOffscreen || now.BoundingRectangle.IsEmpty ? null : now.BoundingRectangle;
        }
        catch (Exception x) when (x is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException) { return null; }
    });

    /// <summary>Where something is right now; null when it's out of sight. The same place as before when the app can't or won't say.</summary>
    public static async Task<Rect?> WhereNowAsync(Clickable thing)
    {
        try
        {
            return await Task.Run<Rect?>(() =>
            {
                var now = thing.Element!.Current;
                return now.IsOffscreen || now.BoundingRectangle.IsEmpty ? null : now.BoundingRectangle;
            }).WaitAsync(TimeSpan.FromMilliseconds(500));
        }
        catch (Exception e) when (e is TimeoutException or ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException) { return thing.Area; }
    }

    /// <summary>Whether a place to write has focus.</summary>
    public static async Task<bool> CanWriteAsync()
    {
        try { return await Task.Run(ContextReader.CanWriteHere).WaitAsync(TimeSpan.FromSeconds(1)); }
        catch (Exception e) when (e is TimeoutException or ElementNotAvailableException or System.Runtime.InteropServices.COMException or InvalidOperationException) { return true; }
    }
}
