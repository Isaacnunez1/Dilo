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
    private (string Id, string Name)? _modelSeen;

    /// <summary>The model in use: with its version once it has answered ("Haiku 1.2"); for ChatGPT, what Codex is set to, if known.</summary>
    public string? ModelName
    {
        get
        {
            if (host.Settings.Ai == AiChoice.ChatGpt)
                return AiModels.CodexModel(Account.Folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"));
            var model = AiModels.Find(host.Settings.ClaudeModel);
            return _modelSeen is { } seen && seen.Id == model.Id ? seen.Name : model.Name;
        }
    }

    /// <summary>Uses another Claude model from the next dictation on.</summary>
    public void SelectModel(string id)
    {
        host.Settings.ClaudeModel = AiModels.Find(id).Id;
        host.SaveSettings();
        if (host.Settings.Ai == AiChoice.Claude && State == AiState.Ready && Exe is { } exe) Use(AiChoice.Claude, exe);
        else host.Raise();
    }

    /// <summary>The account in use for the chosen AI.</summary>
    public AiAccount Account => AiAccounts.Find(host.Settings.Ai, AccountIdOf(host.Settings.Ai));

    /// <summary>The accounts to pick from, with the email each is signed in with (when it can be read).</summary>
    public IReadOnlyList<(AiAccount Account, string? Email)> Accounts { get; private set; } = [];

    private string? AccountIdOf(AiChoice ai) => ai == AiChoice.ChatGpt ? host.Settings.ChatGptAccount : host.Settings.ClaudeAccount;

    private void SetAccountId(string? id)
    {
        if (host.Settings.Ai == AiChoice.ChatGpt) host.Settings.ChatGptAccount = id;
        else host.Settings.ClaudeAccount = id;
        host.SaveSettings();
    }

    private void ReadAccounts()
    {
        var ai = host.Settings.Ai;
        Accounts = ai == AiChoice.Off ? [] : AiAccounts.List(ai).Select(a => (a, AiAccounts.EmailOf(a))).ToList();
    }

    /// <summary>Uses another account: this PC's own sign-in (null) or one added in Dilo.</summary>
    public async Task SelectAccountAsync(string? id)
    {
        SetAccountId(id);
        Problem = null;
        await RefreshAsync();
    }

    /// <summary>Adds an account: a new sign-in, kept apart from this PC's own one, then opens its sign-in.</summary>
    public async Task AddAccountAsync()
    {
        var account = AiAccounts.Add(host.Settings.Ai);
        SetAccountId(account.Id);
        ReadAccounts();
        if (Exe is null) { await RefreshAsync(); return; }
        await SignInAsync();
    }

    /// <summary>Signs an account added in Dilo out and forgets it. This PC's own sign-in is never touched.</summary>
    public async Task RemoveAccountAsync(string id)
    {
        var account = AiAccounts.Find(host.Settings.Ai, id);
        if (account.IsThisPcs) return;
        if (Exe is not null)
        {
            string[] args = host.Settings.Ai == AiChoice.ChatGpt ? ["logout"] : ["auth", "logout"];
            try { await Cli.RunAsync(Exe, args, TimeSpan.FromSeconds(20), account.Env); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { Log.Write("ai", e); }
        }
        DropFixer();
        AiAccounts.Remove(account);
        if (AccountIdOf(host.Settings.Ai) == id) SetAccountId(null);
        await RefreshAsync();
    }

    public static string AppName(AiChoice ai) => ai == AiChoice.ChatGpt ? "Codex" : "Claude Code";
    public static string AiName(AiChoice ai) => ai == AiChoice.ChatGpt ? "ChatGPT" : "Claude";

    /// <summary>Looks again for the chosen AI and whether it's signed in, then gets it ready.</summary>
    public async Task RefreshAsync()
    {
        var gen = ++_generation;
        var ai = host.Settings.Ai;
        DropFixer();
        ReadAccounts();
        if (ai == AiChoice.Off) { Set(AiState.Off); return; }
        Set(AiState.Checking);
        var exe = await Task.Run(() => Cli.Find(ai == AiChoice.ChatGpt ? "codex" : "claude"));
        if (gen != _generation) return;
        Exe = exe;
        if (exe is null) { Set(AiState.NotInstalled); return; }
        var signedIn = await Cli.SignedInAsync(ai, exe, Account.Env);
        if (gen != _generation) return;
        if (signedIn == false) { Set(AiState.SignedOut); return; }
        Use(ai, exe);
    }

    private void Use(AiChoice ai, string exe)
    {
        DropFixer();
        ReadAccounts();
        var folder = Path.Combine(DiloPaths.Root, "ai");
        var env = Account.Env;
        var name = AiName(ai);
        var accountId = Account.Id;
        var model = AiModels.Find(host.Settings.ClaudeModel);
        void Used(TokenCount count) => host.Usage.Add(name, accountId, count);
        Fixer = ai == AiChoice.ChatGpt ? new CodexFixer(exe, folder, env) { Used = Used } : new ClaudeFixer(exe, folder, model.Id, env)
        {
            Used = Used,
            ModelSeen = seen =>
            {
                if (_modelSeen == (model.Id, seen)) return;
                _modelSeen = (model.Id, seen);
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(host.Raise);
            },
        };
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
            // A small window, in case the browser doesn't open by itself; it closes once signed in. The account's
            // own folder goes with it, so the sign-in lands in the account picked in Dilo.
            var title = $"title Sign in to {AiName(ai)} for Dilo by Noctera";
            // With the person's own rights, not Dilo's administrator ones: the sign-in opens their browser.
            var sets = Account.Env is { } own ? string.Concat(own.Select(kv => $"set \"{kv.Key}={kv.Value}\" & ")) : "";
            if (!Platform.Unelevated.StartLine(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c {title} & {sets}\"{Exe}\" {command}", Path.GetTempPath()))
            {
                var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = false, WorkingDirectory = Path.GetTempPath() };
                psi.Arguments = $"/d /c {title} & \"{Exe}\" {command}";
                if (Account.Env is { } env) foreach (var (k, v) in env) psi.Environment[k] = v;
                Process.Start(psi);
            }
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
            if (await Cli.SignedInAsync(ai, Exe, Account.Env) == true)
            {
                Use(ai, Exe);
                return;
            }
        }
        if (gen == _generation) await RefreshAsync();
    }

    /// <summary>How much of the plan the chosen account has used, as Claude Code or Codex reports it (no tokens spent).</summary>
    public async Task<PlanLimits> LimitsAsync()
    {
        var ai = host.Settings.Ai;
        if (ai == AiChoice.Off || Exe is null || State != AiState.Ready) return PlanLimits.Failed("Connect an AI first.");
        var folder = Path.Combine(DiloPaths.Root, "ai", "limits");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        try
        {
            return ai == AiChoice.ChatGpt
                ? await PlanLimits.CodexAsync(Exe, Account.Env, folder, cts.Token)
                : await PlanLimits.ClaudeAsync(Exe, Account.Env, folder, cts.Token);
        }
        catch (OperationCanceledException) { return PlanLimits.Failed($"{AiName(ai)} took too long to say."); }
        catch (Exception e) { Log.Write("limits", e); return PlanLimits.Failed($"Couldn't ask {AiName(ai)}: {e.Message}"); }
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
