using System.Diagnostics;
using Dilo.Core.Text;

namespace Dilo.App.Platform;

/// <summary>An open window: its title and its app.</summary>
internal sealed record OpenWindow(IntPtr Handle, string Title, string App, uint Pid);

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
            list.Add(new OpenWindow(h, title, Friendly.GetValueOrDefault(process, process), pid));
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

    /// <summary>The open window that was named: by its app first, then by its title.</summary>
    public static OpenWindow? Find(string said, IReadOnlyList<OpenWindow> windows)
    {
        var app = NameMatch.Find(said, windows.Select(w => new Named(w.App)).ToList());
        if (app is { Sure: true, Indexes.Count: > 0 }) return windows[app.Indexes[0]];
        var title = NameMatch.Find(said, windows.Select(w => new Named(w.Title)).ToList(), soundAlikes: false);
        return title is { Sure: true, Indexes.Count: > 0 } ? windows[title.Indexes[0]] : null;
    }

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
    public static async Task<string?> OpenAppAsync(string said)
    {
        IReadOnlyList<App> apps;
        try { apps = await AppsAsync().WaitAsync(TimeSpan.FromSeconds(8)); } catch (TimeoutException) { return null; }
        var usable = apps.Where(a => !a.Name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)).ToList();
        var found = NameMatch.Find(said, usable.Select(a => new Named(a.Name)).ToList());
        if (!found.Sure || found.Indexes.Count == 0) return null;
        // "Word" is Word, not "WordPad Help": the shortest name.
        var app = found.Indexes.Select(i => usable[i]).OrderBy(a => a.Name.Length).First();
        Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { @"shell:AppsFolder\" + app.Id } })?.Dispose();
        return app.Name;
    }

    // ---- The web ----

    public static bool BrowserInFront => Browsers.Contains(Native.ForegroundApp().Name ?? "");

    /// <summary>Opens a page: in the browser in front if there is one, otherwise in Windows' default browser.</summary>
    public static void OpenPage(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return;
        var front = Native.ForegroundApp();
        if (Browsers.Contains(front.Name ?? ""))
            try
            {
                using var p = Process.GetProcessById((int)front.Pid);
                if (p.MainModule?.FileName is { } exe)
                {
                    Process.Start(new ProcessStartInfo(exe) { ArgumentList = { uri.AbsoluteUri } })?.Dispose();
                    return;
                }
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException) { Log.Write("page", e); }
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
    }

    private static readonly Dictionary<string, string> Sites = new(StringComparer.OrdinalIgnoreCase)
    {
        ["youtube"] = "www.youtube.com", ["gmail"] = "mail.google.com", ["google"] = "www.google.com", ["google drive"] = "drive.google.com",
        ["google docs"] = "docs.google.com", ["google sheets"] = "sheets.google.com", ["google calendar"] = "calendar.google.com", ["google maps"] = "maps.google.com",
        ["facebook"] = "www.facebook.com", ["instagram"] = "www.instagram.com", ["linkedin"] = "www.linkedin.com", ["twitter"] = "x.com", ["reddit"] = "www.reddit.com",
        ["amazon"] = "www.amazon.com", ["netflix"] = "www.netflix.com", ["github"] = "github.com", ["chatgpt"] = "chatgpt.com", ["chat gpt"] = "chatgpt.com",
        ["claude"] = "claude.ai", ["whatsapp"] = "web.whatsapp.com", ["etsy"] = "www.etsy.com", ["ebay"] = "www.ebay.com",
    };

    public static string? KnownSite(string said) => Sites.GetValueOrDefault(said.Trim());
}
