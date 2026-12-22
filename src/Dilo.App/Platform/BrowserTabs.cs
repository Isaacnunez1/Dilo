using System.Text.Json;
using System.Windows.Automation;
using Dilo.Core.Text;

namespace Dilo.App.Platform;

/// <summary>A browser account on this PC (a Chrome or Edge profile): its folder, the name the browser shows for it, and its address.</summary>
internal sealed record BrowserProfile(string Browser, string Folder, string Name, string Email, IReadOnlyList<string> OtherNames)
{
    /// <summary>What Dilo's settings know it by.</summary>
    public string Key => Browser + "|" + Folder;
}

/// <summary>A tab in an open browser window.</summary>
internal sealed record BrowserTab(OpenWindow Window, string Title, bool Active, int Index, AutomationElement? Element, string Account);

/// <summary>
/// Browser tabs and accounts: which tabs are open in which window, whose account each window is signed in to, going
/// to a tab that isn't the one showing, and opening a page in a given account. Chrome and the browsers built like it.
/// </summary>
internal static class BrowserTabs
{
    private static readonly (string Process, string Brand, string Data)[] Known =
    [
        ("chrome", "Google Chrome", @"Google\Chrome\User Data"),
        ("msedge", "Microsoft Edge", @"Microsoft\Edge\User Data"),
        ("brave", "Brave", @"BraveSoftware\Brave-Browser\User Data"),
    ];

    /// <summary>For CI checks: the folder the browser under test keeps its accounts in.</summary>
    public static string? DataFolder { get; set; }

    private static (DateTime At, IReadOnlyList<BrowserProfile> List) _profiles;

    /// <summary>For CI checks: read the browsers' lists afresh, and what each browser window called itself last time.</summary>
    public static void Forget() => _profiles = default;
    public static IReadOnlyList<string> WindowNames { get; private set; } = [];
    /// <summary>For CI checks: when set, the names of the buttons in each browser window's frame are collected here.</summary>
    public static List<string>? Buttons { get; set; }

    /// <summary>The accounts set up in the browsers on this PC, read from each browser's own list. Nothing is sent anywhere.</summary>
    public static IReadOnlyList<BrowserProfile> Profiles()
    {
        if (DateTime.UtcNow - _profiles.At < TimeSpan.FromSeconds(20) && _profiles.List is not null) return _profiles.List;
        var list = new List<BrowserProfile>();
        foreach (var (process, _, data) in Known)
        {
            var folder = DataFolder is { } given && process == "chrome" ? given
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), data);
            try
            {
                var file = Path.Combine(folder, "Local State");
                if (!File.Exists(file)) continue;
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var doc = JsonDocument.Parse(stream);
                if (!doc.RootElement.TryGetProperty("profile", out var profile) || !profile.TryGetProperty("info_cache", out var cache)) continue;
                foreach (var p in cache.EnumerateObject())
                {
                    string Text(string name) => p.Value.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                    var name = Text("name");
                    var others = new[] { Text("gaia_name"), Text("gaia_given_name"), Text("shortcut_name") }.Where(n => n.Length > 0 && n != name).Distinct().ToList();
                    list.Add(new BrowserProfile(process, p.Name, name.Length > 0 ? name : others.FirstOrDefault() ?? p.Name, Text("user_name"), others));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { Log.Write("accounts", e.GetType().Name); }
        }
        _profiles = (DateTime.UtcNow, list);
        return list;
    }

    /// <summary>The words that mean each account, with the nicknames given in Dilo.</summary>
    public static IReadOnlyList<AccountName> Names(IReadOnlyDictionary<string, string>? nicknames) =>
        Places.Accounts(Profiles().Select(p => (p.Key, p.Name, p.Email, nicknames?.GetValueOrDefault(p.Key) ?? "")).ToList());

    /// <summary>The account a window belongs to, from the name the browser gives the window ("Page - Google Chrome - Work"); "" when it doesn't say.</summary>
    private static string AccountOf(string process, string windowName)
    {
        var brand = Known.FirstOrDefault(k => k.Process.Equals(process, StringComparison.OrdinalIgnoreCase)).Brand;
        if (brand is null) return "";
        var name = windowName.Replace("\u200B", "");
        var at = name.LastIndexOf(" - " + brand, StringComparison.Ordinal);
        string shown;
        if (at >= 0 && at + brand.Length + 3 < name.Length && name[(at + brand.Length + 3)..].StartsWith(" - ", StringComparison.Ordinal))
            shown = name[(at + brand.Length + 6)..].Trim(); // Chrome: the account comes last
        else if (at > 0 && name.LastIndexOf(" - ", at - 1, StringComparison.Ordinal) is > 0 and var before && process.Equals("msedge", StringComparison.OrdinalIgnoreCase))
            shown = name[(before + 3)..at].Trim(); // Edge: it comes before the browser's name
        else return "";
        var profiles = Profiles().Where(p => p.Browser.Equals(process, StringComparison.OrdinalIgnoreCase)).ToList();
        var match = profiles.FirstOrDefault(p => p.Name.Equals(shown, StringComparison.OrdinalIgnoreCase))
            ?? profiles.FirstOrDefault(p => p.OtherNames.Contains(shown, StringComparer.OrdinalIgnoreCase));
        return match?.Key ?? "";
    }

    /// <summary>Every tab of every open browser window, the windows in the order they were last used. Takes a moment: the browsers are asked.</summary>
    public static async Task<IReadOnlyList<BrowserTab>> ReadAsync(IReadOnlyList<OpenWindow> windows, double seconds = 3)
    {
        var browsers = windows.Where(Desk.IsBrowser).Take(8).ToList();
        if (browsers.Count == 0) return [];
        var done = new TaskCompletionSource<IReadOnlyList<BrowserTab>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var tabs = new List<BrowserTab>();
            var names = new List<string>();
            foreach (var window in browsers)
            {
                try { tabs.AddRange(TabsOf(window, names)); }
                catch (Exception e) when (e is ElementNotAvailableException or System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or TimeoutException)
                {
                    // It wouldn't say: the page it shows still counts, from the window's title.
                    Log.Write("tabs", e.GetType().Name);
                    tabs.Add(new BrowserTab(window, TitleWithoutBrand(window), true, 0, null, ""));
                }
            }
            WindowNames = names;
            done.TrySetResult(tabs);
        }) { IsBackground = true, Name = "Dilo tabs" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        try { return await done.Task.WaitAsync(TimeSpan.FromSeconds(seconds)); }
        catch (TimeoutException)
        {
            Log.Write("tabs", "the browser took too long to answer");
            return browsers.Select(w => new BrowserTab(w, TitleWithoutBrand(w), true, 0, null, "")).ToList();
        }
    }

    private static List<BrowserTab> TabsOf(OpenWindow window, List<string> names)
    {
        var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.Full, TreeScope = TreeScope.Element };
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(SelectionItemPattern.IsSelectedProperty);
        var found = new List<(string Name, bool Selected, AutomationElement Element)>();
        string windowName;
        using (cache.Activate())
        {
            var root = AutomationElement.FromHandle(window.Handle);
            windowName = root.GetUpdatedCache(cache).Cached.Name ?? "";
            names.Add(windowName);
            // The browser's own frame only: the page (a Document) can be huge, and has "tabs" of its own that aren't these.
            var level = new List<AutomationElement> { root };
            var budget = 700;
            for (var depth = 0; depth < 12 && level.Count > 0 && budget > 0 && (found.Count == 0 || Buttons is not null); depth++)
            {
                var next = new List<AutomationElement>();
                foreach (var parent in level)
                {
                    AutomationElementCollection children;
                    try { children = parent.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition); }
                    catch (Exception e) when (e is ElementNotAvailableException or System.Runtime.InteropServices.COMException) { continue; }
                    foreach (AutomationElement child in children)
                    {
                        if (--budget <= 0) break;
                        var type = child.Cached.ControlType;
                        if (type == ControlType.Document) continue;
                        if (type == ControlType.TabItem)
                        {
                            var selected = child.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty, true) is true;
                            found.Add((child.Cached.Name ?? "", selected, child));
                        }
                        else
                        {
                            if (Buttons is { Count: < 400 } seen && (type == ControlType.Button || type == ControlType.MenuItem) && child.Cached.Name is { Length: > 0 } label)
                                seen.Add(label.Length > 50 ? label[..50] : label);
                            next.Add(child);
                        }
                    }
                }
                level = next;
            }
        }
        var account = AccountOf(window.Process, windowName);
        // Which one is showing: the one the browser says, else the one whose name the window's title starts with.
        var title = TitleWithoutBrand(window);
        if (found.Count > 0 && !found.Any(f => f.Selected))
        {
            var at = found.FindIndex(f => f.Name.Length > 0 && title.StartsWith(Clean(f.Name), StringComparison.OrdinalIgnoreCase));
            if (at >= 0) found[at] = (found[at].Name, true, found[at].Element);
        }
        // A window that doesn't say what's in it still counts for the page it shows.
        if (found.Count == 0) return [new BrowserTab(window, title, true, 0, null, account)];
        return found.Select((f, i) => new BrowserTab(window, f.Selected && title.Length > 0 ? title : Clean(f.Name), f.Selected, i, f.Element, account)).ToList();
    }

    /// <summary>The tab's own title: browsers add notes for screen readers after it ("- Memory usage - 120 MB", "- Audio playing").</summary>
    private static string Clean(string name)
    {
        foreach (var note in new[] { " - Memory usage", " - Audio playing", " - Audio muted", " - Network error", " - Pinned", " - Part of group", " - Camera", " - Microphone", " - Unread" })
            if (name.IndexOf(note, StringComparison.OrdinalIgnoreCase) is > 0 and var at) name = name[..at];
        return name.Trim();
    }

    private static string TitleWithoutBrand(OpenWindow window)
    {
        var title = window.Title.Replace("\u200B", "");
        foreach (var (_, brand, _) in Known)
            if (title.LastIndexOf(" - " + brand, StringComparison.Ordinal) is > 0 and var at) return title[..at].Trim();
        return title.Trim();
    }

    /// <summary>Brings the tab's window forward and shows the tab. False when the browser wouldn't.</summary>
    public static async Task<bool> ShowAsync(BrowserTab tab)
    {
        if (!await Desk.ShowAsync(tab.Window.Handle)) return false;
        if (tab.Active) return true;
        var start = Clean(tab.Title);
        bool Showing() => start.Length > 0 && Native.TitleOf(tab.Window.Handle).Replace("\u200B", "").StartsWith(start.Length > 24 ? start[..24] : start, StringComparison.OrdinalIgnoreCase);
        async Task<bool> ShownAsync()
        {
            for (var i = 0; i < 10; i++) { if (Showing()) return true; await Task.Delay(60); }
            return Showing();
        }
        // The browser's own way first.
        if (tab.Element is { } element)
        {
            var asked = await Task.Run(() =>
            {
                try
                {
                    if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select)) { ((SelectionItemPattern)select).Select(); return true; }
                    if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke)) { ((InvokePattern)invoke).Invoke(); return true; }
                }
                catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException) { }
                return false;
            });
            if (asked && await ShownAsync()) return true;
        }
        // Then the keys every browser has: Ctrl + 1 to 8 for the first eight tabs.
        await Typist.WaitForKeysUpAsync();
        if (tab.Index < 8)
        {
            Native.Chord([Native.VK_CONTROL, (ushort)('1' + tab.Index)]);
            if (await ShownAsync()) return true;
        }
        // Then a click on it, if it's in sight.
        if (tab.Element is { } visible)
        {
            var area = await Task.Run(() => { try { return visible.Current.BoundingRectangle; } catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException) { return System.Windows.Rect.Empty; } });
            if (!area.IsEmpty && area.Width > 8)
            {
                Native.GetCursorPos(out var was);
                Native.SetCursorPos((int)(area.X + Math.Min(area.Width / 2, 60)), (int)(area.Y + area.Height / 2));
                await Task.Delay(60);
                Native.Send(Native.Mouse(Native.ButtonsSwapped ? 0x0008u : 0x0002u), Native.Mouse(Native.ButtonsSwapped ? 0x0010u : 0x0004u));
                await Task.Delay(80);
                Native.SetCursorPos(was.X, was.Y);
                if (await ShownAsync()) return true;
            }
        }
        // No title to check by (a blank tab): take the browser's word for it.
        return start.Length == 0;
    }

    /// <summary>Opens a page (or just a window) in that account's browser. False when the browser isn't installed where expected.</summary>
    public static bool Open(BrowserProfile profile, string? url, bool newWindow = false)
    {
        var exe = Desk.Windows().Where(w => w.Process.Equals(profile.Browser, StringComparison.OrdinalIgnoreCase)).Select(w => Desk.ExeOf(w.Pid)).FirstOrDefault(e => e is not null)
            ?? Installed(profile.Browser);
        if (exe is null) return false;
        var arguments = new List<string> { "--profile-directory=" + profile.Folder };
        if (DataFolder is { } data && profile.Browser == "chrome") arguments.Add("--user-data-dir=" + data);
        if (newWindow || url is null) arguments.Add("--new-window");
        if (url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps) arguments.Add(uri.AbsoluteUri);
        return Desk.Start(exe, arguments.ToArray());
    }

    private static string? Installed(string process)
    {
        var relative = process switch { "chrome" => @"Google\Chrome\Application\chrome.exe", "msedge" => @"Microsoft\Edge\Application\msedge.exe", _ => @"BraveSoftware\Brave-Browser\Application\brave.exe" };
        foreach (var root in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData })
            if (Path.Combine(Environment.GetFolderPath(root), relative) is var path && File.Exists(path)) return path;
        return null;
    }
}
