using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using Dilo.Core.Updates;
using Microsoft.Win32;

namespace Dilo.App.Platform;

/// <summary>Only one Dilo runs. Opening it again shows the running one; "Dilo.exe --quit" closes it (the installer uses that).</summary>
internal sealed class SingleInstance : IDisposable
{
    private const string Name = @"Local\Noctera.Dilo";
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show, _quit;
    private RegisteredWaitHandle? _showWait, _quitWait;

    public bool IsFirst { get; }

    public SingleInstance()
    {
        _mutex = new Mutex(true, Name, out var created);
        IsFirst = created;
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, Name + ".Show");
        _quit = new EventWaitHandle(false, EventResetMode.AutoReset, Name + ".Quit");
    }

    public void Listen(Action show, Action quit)
    {
        _showWait = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, -1, false);
        _quitWait = ThreadPool.RegisterWaitForSingleObject(_quit, (_, _) => quit(), null, -1, true);
    }

    public void AskToShow() => _show.Set();

    /// <summary>Asks the running Dilo to close and waits for it (up to 10 s).</summary>
    public static bool AskToQuit()
    {
        try
        {
            using var quit = EventWaitHandle.OpenExisting(Name + ".Quit");
            quit.Set();
        }
        catch (WaitHandleCannotBeOpenedException) { return true; }
        for (var i = 0; i < 100; i++)
        {
            if (!Mutex.TryOpenExisting(Name, out var m)) return true;
            m.Dispose();
            Thread.Sleep(100);
        }
        return false;
    }

    public void Dispose()
    {
        _showWait?.Unregister(null);
        _quitWait?.Unregister(null);
        _show.Dispose();
        _quit.Dispose();
        if (IsFirst) try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
        _mutex.Dispose();
    }
}

/// <summary>The "start with Windows" entry, for this person only.</summary>
internal static class StartWithWindows
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Value = "Dilo";

    public static bool IsOn
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue(Value) is string;
        }
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        if (on) k.SetValue(Value, $"\"{Environment.ProcessPath}\" --background");
        else k.DeleteValue(Value, throwOnMissingValue: false);
    }
}

/// <summary>Checks GitHub Releases for a newer Dilo, downloads its installer, checks it, and runs it quietly.</summary>
internal static class Updater
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(5),
        DefaultRequestHeaders = { { "User-Agent", "Dilo-updater" }, { "Accept", "application/vnd.github+json" } },
    };

    public static async Task<AvailableUpdate?> CheckAsync(CancellationToken ct = default)
    {
        using var response = await Http.GetAsync(UpdateCheck.LatestReleaseApi, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // no release yet
        response.EnsureSuccessStatusCode();
        return UpdateCheck.FromRelease(await response.Content.ReadAsStringAsync(ct), AppInfo.Version);
    }

    public static async Task<string> DownloadAsync(AvailableUpdate update, IProgress<double>? progress, CancellationToken ct = default)
    {
        var folder = Path.Combine(Path.GetTempPath(), "Dilo-update");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, Path.GetFileName(update.InstallerName));
        using (var response = await Http.GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? update.Size;
            await using var from = await response.Content.ReadAsStreamAsync(ct);
            await using var to = File.Create(file);
            var buffer = new byte[81920];
            long done = 0;
            int n;
            while (true)
            {
                // A connection that goes quiet is given up on, instead of sitting at the same percentage for ever.
                using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
                quiet.CancelAfter(TimeSpan.FromSeconds(60));
                try { n = await from.ReadAsync(buffer, quiet.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("The download stopped coming. Check the internet connection and try again."); }
                if (n <= 0) break;
                await to.WriteAsync(buffer.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress?.Report((double)done / total);
            }
        }
        if (update.Size > 0 && new FileInfo(file).Length != update.Size) throw new InvalidDataException("The download was incomplete. Try again.");
        if (update.Sha256 is { } expected)
        {
            await using var s = File.OpenRead(file);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(s, ct)).ToLowerInvariant();
            if (actual != expected) { File.Delete(file); throw new InvalidDataException("The download did not match the release. It was deleted."); }
        }
        return file;
    }

    /// <summary>Runs the installer quietly: it closes Dilo, updates it and opens its window again.</summary>
    public static Process? RunInstaller(string file)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = true };
        // An update leaves "start with Windows" and the desktop icon as the person has them now (switched off stays off).
        foreach (var a in new[] { "/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/REOPEN=window", "/MERGETASKS=!startup,!desktopicon" }) start.ArgumentList.Add(a);
        return Process.Start(start);
    }

    /// <summary>Installers of updates long done, and downloads cut off by a quit: cleared at start, quietly.</summary>
    public static void CleanUp(string? keep = null)
    {
        try
        {
            var folder = Path.Combine(Path.GetTempPath(), "Dilo-update");
            if (!Directory.Exists(folder)) return;
            foreach (var f in Directory.GetFiles(folder))
                if (!string.Equals(f, keep, StringComparison.OrdinalIgnoreCase) && DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromHours(6))
                    try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
