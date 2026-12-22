using System.Diagnostics;
using System.Text.Json;

namespace Dilo.Core.Ai;

/// <summary>Finds and runs the official Claude Code and Codex apps, which carry the person's own sign-in.</summary>
public static class Cli
{
    /// <summary>
    /// Keeps the person's own Claude Code hooks (a sound when Claude finishes, a script on every prompt) from running
    /// for each dictation: Dilo's sessions run in their own folder, and this is that folder's own setting.
    /// </summary>
    public static void NoHooks(string folder)
    {
        try
        {
            var settings = Path.Combine(folder, ".claude", "settings.json");
            if (File.Exists(settings)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
            File.WriteAllText(settings, "{\n  \"disableAllHooks\": true\n}\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The app's full path, or null when it isn't installed. Tests and CI point Dilo at a stand-in with
    /// DILO_CLAUDE or DILO_CODEX.
    /// </summary>
    public static string? Find(string name)
    {
        var env = Environment.GetEnvironmentVariable("DILO_" + name.ToUpperInvariant());
        if (!string.IsNullOrWhiteSpace(env)) return File.Exists(env) ? env : null;

        var windows = OperatingSystem.IsWindows();
        var names = windows ? new[] { name + ".exe", name + ".cmd", name + ".bat" } : [name];
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        // Where the official installers put them, in case Dilo started before PATH was updated.
        dirs.Add(Path.Combine(home, ".local", "bin"));
        if (windows)
        {
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "claude"));
        }
        foreach (var dir in dirs)
            foreach (var n in names)
            {
                try
                {
                    var path = Path.Combine(dir.Trim('"'), n);
                    if (File.Exists(path)) return path;
                }
                catch (ArgumentException) { }
            }
        return null;
    }

    /// <summary>
    /// A start for <paramref name="exe"/> with <paramref name="args"/>. A .cmd (an npm install) has to go through
    /// cmd.exe; Dilo's own arguments never hold characters cmd.exe treats specially.
    /// </summary>
    public static ProcessStartInfo Start(string exe, IEnumerable<string> args, string workingDirectory, IReadOnlyDictionary<string, string>? env = null)
    {
        ProcessStartInfo psi;
        if (exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || exe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            var line = string.Join(" ", args.Select(Quote));
            psi = new ProcessStartInfo("cmd.exe") { Arguments = $"/d /s /c \"\"{exe}\" {line}\"" };
        }
        else if (exe.EndsWith(".py", StringComparison.OrdinalIgnoreCase))
        {
            // A stand-in used by tests.
            psi = new ProcessStartInfo(OperatingSystem.IsWindows() ? "python" : "python3");
            psi.ArgumentList.Add(exe);
            foreach (var a in args) psi.ArgumentList.Add(a);
        }
        else
        {
            psi = new ProcessStartInfo(exe);
            foreach (var a in args) psi.ArgumentList.Add(a);
        }
        psi.WorkingDirectory = workingDirectory;
        // Which account: an account Dilo signed in to keeps its own folder (see AiAccounts).
        if (env is not null) foreach (var (k, v) in env) psi.Environment[k] = v;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardInput = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = System.Text.Encoding.UTF8;
        psi.StandardErrorEncoding = System.Text.Encoding.UTF8;
        psi.StandardInputEncoding = new System.Text.UTF8Encoding(false);
        return psi;
    }

    private static string Quote(string a) => a.Length == 0 ? "\"\"" : a.Any(c => c is ' ' or '\t') ? $"\"{a}\"" : a;

    /// <summary>Runs a short command and returns its exit code and everything it printed.</summary>
    public static async Task<(int Code, string Output)> RunAsync(string exe, IEnumerable<string> args, TimeSpan timeout,
        IReadOnlyDictionary<string, string>? env = null)
    {
        var psi = Start(exe, args, Path.GetTempPath(), env);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"{exe} didn't start.");
        p.StandardInput.Close();
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeout);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch (InvalidOperationException) { } return (-1, "timed out"); }
        return (p.ExitCode, await outTask + "\n" + await errTask);
    }

    /// <summary>Is the person signed in to this app? Null when the answer couldn't be read.</summary>
    public static async Task<bool?> SignedInAsync(AiChoice ai, string exe, IReadOnlyDictionary<string, string>? env = null)
    {
        try
        {
            if (ai == AiChoice.ChatGpt) return (await RunAsync(exe, ["login", "status"], TimeSpan.FromSeconds(20), env)).Code == 0;
            var (_, output) = await RunAsync(exe, ["auth", "status", "--json"], TimeSpan.FromSeconds(20), env);
            return ClaudeLoggedIn(output);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { return null; }
    }

    /// <summary>Reads `claude auth status --json`, allowing for extra lines around it (update notices).</summary>
    public static bool? ClaudeLoggedIn(string output)
    {
        int start = output.IndexOf('{'), end = output.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            try
            {
                using var doc = JsonDocument.Parse(output[start..(end + 1)]);
                if (doc.RootElement.TryGetProperty("loggedIn", out var v)) return v.ValueKind == JsonValueKind.True;
            }
            catch (JsonException) { }
        }
        var low = output.ToLowerInvariant();
        if (low.Contains("not logged in") || low.Contains("not signed in")) return false;
        if (low.Contains("logged in")) return true;
        return null;
    }
}
