using System.Diagnostics;
using Dilo.App.Platform;
using Dilo.Core.Ai;
using Dilo.Core.Storage;

namespace Dilo.App.Dictation;

/// <summary>Where the chosen AI stands, for the settings window.</summary>
internal enum AiState { Off, Checking, NotInstalled, Installing, SignedOut, SigningIn, Ready }

/// <summary>
/// The person's own AI: finds Claude Code or Codex on this PC, checks they're signed in, installs Claude Code
/// and opens the sign-in when asked, and keeps the fixer that dictations go through.
/// </summary>
internal sealed class AiConnection(DiloHost host) : IDisposable
{
    public AiState State { get; private set; } = AiState.Off;
    public string? Exe { get; private set; }
    /// <summary>The last thing that went wrong with the AI, in plain words.</summary>
    public string? Problem { get; set; }
    /// <summary>The fixer dictations use: only when the AI is installed and signed in.</summary>
    public IAiFixer? Fixer { get; private set; }

    private int _generation;

    public static string AppName(AiChoice ai) => ai == AiChoice.ChatGpt ? "Codex" : "Claude Code";
    public static string AiName(AiChoice ai) => ai == AiChoice.ChatGpt ? "ChatGPT" : "Claude";

    /// <summary>Looks again for the chosen AI and whether it's signed in, then gets it ready.</summary>
    public async Task RefreshAsync()
    {
        var gen = ++_generation;
        var ai = host.Settings.Ai;
        DropFixer();
        if (ai == AiChoice.Off) { Set(AiState.Off); return; }
        Set(AiState.Checking);
        var exe = await Task.Run(() => Cli.Find(ai == AiChoice.ChatGpt ? "codex" : "claude"));
        if (gen != _generation) return;
        Exe = exe;
        if (exe is null) { Set(AiState.NotInstalled); return; }
        var signedIn = await Cli.SignedInAsync(ai, exe);
        if (gen != _generation) return;
        if (signedIn == false) { Set(AiState.SignedOut); return; }
        Use(ai, exe);
    }

    private void Use(AiChoice ai, string exe)
    {
        DropFixer();
        var folder = Path.Combine(DiloPaths.Root, "ai");
        Fixer = ai == AiChoice.ChatGpt ? new CodexFixer(exe, folder) : new ClaudeFixer(exe, folder);
        Problem = null;
        Set(AiState.Ready);
        if (Fixer is ClaudeFixer claude) _ = WarmAsync(claude);
    }

    private async Task WarmAsync(ClaudeFixer claude)
    {
        try { await claude.WarmUpAsync(); }
        catch (Exception e) { Problem = "Claude Code didn't start: " + e.Message; Log.Write("ai", e); host.Raise(); }
    }

    /// <summary>Installs Claude Code with Anthropic's own installer, out of sight, then checks again.</summary>
    public async Task InstallClaudeAsync()
    {
        Set(AiState.Installing);
        try
        {
            var psi = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", "irm https://claude.ai/install.ps1 | iex" })
                psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEndAsync();
            var errors = p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(10));
            Log.Write("ai", "Claude Code install: " + (await output).Trim() + " " + (await errors).Trim());
            if (p.ExitCode != 0) Problem = "Claude Code didn't install. Try again, or install it from claude.com/claude-code.";
        }
        catch (Exception e)
        {
            Problem = "Claude Code didn't install: " + e.Message;
            Log.Write("ai", e);
        }
        await RefreshAsync();
    }

    /// <summary>
    /// Opens the AI's own sign-in, in the browser. A small window shows the link in case the browser doesn't
    /// open; Dilo watches for the sign-in and closes nothing itself.
    /// </summary>
    public async Task SignInAsync()
    {
        if (Exe is null) return;
        var ai = host.Settings.Ai;
        var gen = ++_generation;
        Set(AiState.SigningIn);
        try
        {
            var command = ai == AiChoice.ChatGpt ? "login" : "auth login";
            var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = true, WorkingDirectory = Path.GetTempPath() };
            psi.Arguments = $"/d /c title Sign in to {AiName(ai)} for Dilo by Noctera & \"{Exe}\" {command}";
            Process.Start(psi);
        }
        catch (Exception e)
        {
            Problem = "The sign-in didn't open: " + e.Message;
            Log.Write("ai", e);
            await RefreshAsync();
            return;
        }
        // Watch for the sign-in for up to five minutes.
        for (var i = 0; i < 100 && gen == _generation; i++)
        {
            await Task.Delay(3000);
            if (gen != _generation) return;
            if (await Cli.SignedInAsync(ai, Exe) == true)
            {
                Use(ai, Exe);
                return;
            }
        }
        if (gen == _generation) await RefreshAsync();
    }

    /// <summary>Sends a sample dictation through the AI, for the Try button.</summary>
    public async Task<string> TestAsync()
    {
        if (Fixer is not { } fixer) return "Connect an AI first.";
        const string sample = "can you send the no terra deck to sarah before lunch";
        var polished = await new Polisher().PolishAsync(sample, host.Settings.Words.Append("Noctera").Distinct().ToList(), fixer, TimeSpan.FromSeconds(30));
        if (polished.AiProblem is { } p) { Problem = p; host.Raise(); return p; }
        Problem = null;
        return $"Heard “{sample}”, typed “{polished.Text}” ({polished.AiTook.TotalSeconds:0.0} s).";
    }

    private void Set(AiState state)
    {
        State = state;
        host.Raise();
    }

    private void DropFixer()
    {
        Fixer?.Dispose();
        Fixer = null;
    }

    public void Dispose()
    {
        _generation++;
        DropFixer();
    }
}
