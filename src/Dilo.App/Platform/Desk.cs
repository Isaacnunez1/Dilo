using System.Diagnostics;
using Dilo.Core.Text;

namespace Dilo.App.Platform;

/// <summary>An open window: its title and its app.</summary>
internal sealed record OpenWindow(IntPtr Handle, string Title, string App, uint Pid, string Process = "");

/// <summary>The open windows and installed apps: listing them, and bringing one to the front.</summary>
internal static class Desk
{
    /// <summary>What people call apps whose program has another name.</summary>
    private static readonly Dictionary<string, string> Friendly = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Google Chrome", ["msedge"] = "Microsoft Edge", ["firefox"] = "Firefox", ["brave"] = "Brave", ["explorer"] = "File Explorer",
        ["code"] = "Visual Studio Code VS Code", ["winword"] = "Word", ["excel"] = "Excel", ["powerpnt"] = "PowerPoint", ["outlook"] = "Outlook",
        ["olk"] = "Outlook", ["ms-teams"] = "Teams", ["windowsterminal"] = "Terminal", ["notepad"] = "Notepad", ["spotify"] = "Spotify",
    };
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase) { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc" };

    /// <summary>The windows one could Alt + Tab to, the most recent first.</summary>
    public static List<OpenWindow> Windows()
    {
        var list = new List<OpenWindow>();
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h)) return true;
            if ((Native.GetWindowLongW(h, Native.GWL_EXSTYLE) & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0) return true;
            if (Native.DwmGetWindowAttribute(h, 14, out var cloaked, 4) == 0 && cloaked != 0) return true; // on another desktop, or a sleeping Store app
            if (IsShell(h)) return true;
            var title = Native.TitleOf(h);
            if (title.Length == 0) return true;
            Native.GetWindowThreadProcessId(h, out var pid);
            var process = ProcessName(pid);
            list.Add(new OpenWindow(h, title, Friendly.GetValueOrDefault(process, process), pid, process));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>The desktop and the taskbar: never closed or resized.</summary>
    public static bool IsShell(IntPtr h) => Native.ClassOf(h) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

    private static string ProcessName(uint pid)
    {
        try { using var p = Process.GetProcessById((int)pid); return p.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return ""; }
    }

    /// <summary>What the engine tends to write for names it doesn't know.</summary>
    private static readonly Dictionary<string, string> Heard = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cloud"] = "claude", ["clawed"] = "claude", ["claud"] = "claude", ["clod"] = "claude", ["clawd"] = "claude", ["klaud"] = "claude", ["cloud ai"] = "claude",
        ["claude ai"] = "claude", ["crome"] = "chrome", ["krome"] = "chrome", ["crow"] = "chrome", ["chrome browser"] = "chrome", ["google"] = "google chrome",
        ["dillo"] = "dilo", ["dilow"] = "dilo", ["dillow"] = "dilo", ["dello"] = "dilo", ["dee lo"] = "dilo", ["d lo"] = "dilo", ["de lo"] = "dilo",
        ["files"] = "file explorer", ["my files"] = "file explorer", ["file manager"] = "file explorer", ["explorer"] = "file explorer", ["folders"] = "file explorer",
        ["chat gpt"] = "chatgpt", ["chat g p t"] = "chatgpt", ["vs code"] = "visual studio code", ["code"] = "visual studio code", ["v s code"] = "visual studio code", ["power point"] = "powerpoint",
        ["note pad"] = "notepad", ["calc"] = "calculator", ["mail"] = "outlook", ["what's app"] = "whatsapp", ["whats app"] = "whatsapp", ["you tube"] = "youtube",
    };

    /// <summary>The name as it was probably meant, then as it was heard.</summary>
    public static IEnumerable<string> Names(string said)
    {
        said = said.Trim();
        if (Heard.TryGetValue(said, out var meant)) yield return meant;
        yield return said;
    }

    public static bool IsBrowser(OpenWindow w) => Browsers.Contains(w.Process);

    /// <summary>The open window that was named: by its app first, then by its title; then the one app that sounds like it.</summary>
    public static OpenWindow? Find(string said, IReadOnlyList<OpenWindow> windows, bool byAppOnly = false, bool near = true)
    {
        if (said.Trim() is "browser" or "web browser" or "internet" or "web") return windows.FirstOrDefault(IsBrowser);
        var apps = windows.Select(w => new Named(w.App)).ToList();
        foreach (var name in Names(said))
        {
            var app = NameMatch.Find(name, apps, soundAlikes: false);
            if (app.Indexes.Count > 0) return windows[app.Indexes[0]];
            if (byAppOnly) continue;
            var title = NameMatch.Find(name, windows.Select(w => new Named(w.Title)).ToList(), soundAlikes: false);
            if (title.Indexes.Count > 0) return windows[title.Indexes[0]];
        }
        if (!near) return null;
        // Among the few windows that are open, a near-miss is enough when it points at one app only.
        var close = NameMatch.Find(said, apps);
        return close.Indexes.Count > 0 && close.Indexes.Select(i => windows[i].App).Distinct().Count() == 1 ? windows[close.Indexes[0]] : null;
    }

    internal static string? ExeOf(uint pid)
    {
        try { using var p = Process.GetProcessById((int)pid); return p.MainModule?.FileName; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException) { return null; }
    }

    internal static bool Start(string exe, params string[] arguments)
    {
        try
        {
            // With the person's own rights, not Dilo's administrator ones.
            if (Unelevated.Start(exe, arguments)) return true;
            var start = new ProcessStartInfo(exe);
            foreach (var a in arguments) start.ArgumentList.Add(a);
            Process.Start(start)?.Dispose();
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Log.Write("start", e); return false; }
    }

    private static string NewWindowFlag(string exe) => Path.GetFileNameWithoutExtension(exe).Equals("firefox", StringComparison.OrdinalIgnoreCase) ? "-new-window" : "--new-window";


    /// <summary>Brings a window to the front. Windows only lets an app do that right after it "typed", hence the key that does nothing.</summary>
    public static async Task<bool> ShowAsync(IntPtr h)
    {
        if (Native.IsIconic(h)) Native.ShowWindow(h, 9); // restore
        for (var i = 0; i < 4; i++)
        {
            Native.Send(Native.Key(Native.VK_MASK, false), Native.Key(Native.VK_MASK, true));
            await Task.Delay(30);
            Native.SetForegroundWindow(h);
            await Task.Delay(120);
            if (Native.GetForegroundWindow() == h) return true;
            var front = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _);
            var mine = Native.GetCurrentThreadId();
            if (front != 0 && front != mine && Native.AttachThreadInput(mine, front, true))
            {
                Native.BringWindowToTop(h);
                Native.SetForegroundWindow(h);
                Native.AttachThreadInput(mine, front, false);
            }
            await Task.Delay(120);
            if (Native.GetForegroundWindow() == h) return true;
        }
        return false;
    }

    // ---- Installed apps ----

    private sealed record App(string Name, string Id);
    private static Task<IReadOnlyList<App>>? _apps;
    private static DateTime _appsAt;

    /// <summary>Every app in the Start menu, Store apps included (Windows' own list, shell:AppsFolder).</summary>
    private static Task<IReadOnlyList<App>> AppsAsync()
    {
        if (_apps is not null && DateTime.UtcNow - _appsAt < TimeSpan.FromMinutes(10)) return _apps;
        _appsAt = DateTime.UtcNow;
        var done = new TaskCompletionSource<IReadOnlyList<App>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var list = new List<App>();
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
                foreach (dynamic item in shell.NameSpace("shell:AppsFolder").Items()) list.Add(new App((string)item.Name, (string)item.Path));
            }
            catch (Exception e) { Log.Write("apps", e); }
            done.TrySetResult(list);
        }) { IsBackground = true, Name = "Dilo apps" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return _apps = done.Task;
    }

    /// <summary>Starts the app that was named; its name, or null when there's none.</summary>
    /// <param name="exactly">Only an app whose name is, or starts with, what was said.</param>
    public static async Task<string?> OpenAppAsync(string said, bool exactly = false)
    {
        IReadOnlyList<App> apps;
        try { apps = await AppsAsync().WaitAsync(TimeSpan.FromSeconds(8)); } catch (TimeoutException) { return null; }
        var usable = apps.Where(a => !a.Name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)).ToList();
        var names = usable.Select(a => a.Name).ToList();
        var found = Names(said).Select(n => NameMatch.FindApp(n, names, exactly)).FirstOrDefault(m => m.Indexes.Count > 0) ?? NameMatches.None;
        if (!found.Sure || found.Indexes.Count == 0) return null;
        // "Word" is Word, not "WordPad Help": the shortest name.
        var app = found.Indexes.Select(i => usable[i]).OrderBy(a => NameMatch.Bare(a.Name).Length).First();
        if (!Unelevated.Start(@"shell:AppsFolder\" + app.Id))
            Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { @"shell:AppsFolder\" + app.Id } })?.Dispose();
        return app.Name;
    }

    // ---- The web ----

    public static bool BrowserInFront => Browsers.Contains(Native.ForegroundApp().Name ?? "");

    /// <summary>Opens a page: in the browser in front if there is one, otherwise in one that's open, otherwise in Windows' default browser.</summary>
    public static void OpenPage(string url, bool newWindow = false)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return;
        var front = Native.ForegroundApp();
        var exe = Browsers.Contains(front.Name ?? "") ? ExeOf(front.Pid) : null;
        if (exe is null && newWindow) exe = Windows().Where(IsBrowser).Select(w => ExeOf(w.Pid)).FirstOrDefault(e => e is not null) ?? DefaultBrowser();
        if (exe is not null && (newWindow ? Start(exe, NewWindowFlag(exe), uri.AbsoluteUri) : Start(exe, uri.AbsoluteUri))) return;
        try { if (!Unelevated.Start(uri.AbsoluteUri)) Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Log.Write("page", e); }
    }

    /// <summary>The program Windows opens web pages with, if it's a browser Dilo knows.</summary>
    private static string? DefaultBrowser()
    {
        try
        {
            using var choice = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
            if (choice?.GetValue("ProgId") is not string id) return null;
            using var command = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(id + @"\shell\open\command");
            var line = command?.GetValue(null) as string ?? "";
            var exe = line.StartsWith('"') ? line[1..].Split('"')[0] : line.Split(' ')[0];
            return File.Exists(exe) && Browsers.Contains(Path.GetFileNameWithoutExtension(exe)) ? exe : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    private static readonly Dictionary<string, string> Sites = new(StringComparer.OrdinalIgnoreCase)
    {
        ["youtube"] = "www.youtube.com", ["gmail"] = "mail.google.com", ["google"] = "www.google.com", ["google drive"] = "drive.google.com",
        ["google docs"] = "docs.google.com", ["google sheets"] = "sheets.google.com", ["google calendar"] = "calendar.google.com", ["google maps"] = "maps.google.com",
        ["facebook"] = "www.facebook.com", ["instagram"] = "www.instagram.com", ["linkedin"] = "www.linkedin.com", ["twitter"] = "x.com", ["reddit"] = "www.reddit.com",
        ["amazon"] = "www.amazon.com", ["netflix"] = "www.netflix.com", ["github"] = "github.com", ["chatgpt"] = "chatgpt.com", ["chat gpt"] = "chatgpt.com",
        ["claude"] = "claude.ai", ["whatsapp"] = "web.whatsapp.com", ["etsy"] = "www.etsy.com", ["ebay"] = "www.ebay.com",
    };

    public static string? KnownSite(string said) => Names(said).Select(n => Sites.GetValueOrDefault(n)).FirstOrDefault(s => s is not null);
}
