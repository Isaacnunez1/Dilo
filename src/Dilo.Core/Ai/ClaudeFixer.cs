using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace Dilo.Core.Ai;

/// <summary>
/// Claude, through the person's own Claude Code sign-in. Dilo keeps one Claude Code session running in the
/// background (no tools, its own rules, nothing saved), so each dictation is one quick turn: about half a
/// second once it's warm. The session is renewed every <see cref="TurnsPerSession"/> dictations, so earlier
/// ones don't pile up.
/// </summary>
public sealed class ClaudeFixer : IAiFixer
{
    public const int TurnsPerSession = 20;
    /// <summary>Claude's quickest model: fast enough to wait for.</summary>
    public const string DefaultModel = "haiku";

    private readonly string _exe;
    private readonly string _folder;
    private readonly string _model;
    private readonly SemaphoreSlim _one = new(1, 1);
    private Process? _process;
    private Channel<JsonObject>? _results;
    private int _turns;
    private int _skip; // answers still to come for requests that gave up waiting
    private bool _disposed;

    public string Name => "Claude";
    public string? Problem { get; private set; }

    /// <summary>Told the tokens each turn used (from a background thread).</summary>
    public Action<TokenCount>? Used { get; set; }
    /// <summary>Told the exact model each turn used, such as "Haiku 1.2" (from a background thread).</summary>
    public Action<string>? ModelSeen { get; set; }
    private double _costSoFar; // Claude Code reports the session's cost so far, not each turn's

    private readonly IReadOnlyDictionary<string, string>? _env;

    private readonly string _system;
    private ClaudeFixer? _rewriter, _commander;

    public ClaudeFixer(string exe, string folder, string model = DefaultModel, IReadOnlyDictionary<string, string>? env = null, string? system = null)
    {
        _system = system ?? AiPrompt.System;
        _env = env;
        _exe = exe;
        _folder = folder;
        _model = model;
        Directory.CreateDirectory(folder);
        Cli.NoHooks(folder);
    }

    /// <summary>Starts the session ahead of the first dictation, so that one is quick too.</summary>
    public async Task WarmUpAsync(CancellationToken ct = default)
    {
        await _one.WaitAsync(ct);
        try { EnsureStarted(); }
        finally { _one.Release(); }
    }

    public Task<string?> FixAsync(FixRequest request, CancellationToken ct) => AskAsync(AiPrompt.Message(request), ct);

    /// <summary>Rewrites go to a second session with their own rules, started the first time one's asked for.</summary>
    public Task<string?> RewriteAsync(RewriteRequest request, CancellationToken ct)
    {
        _rewriter ??= new ClaudeFixer(_exe, Path.Combine(_folder, "rewrite"), _model, _env, AiPrompt.RewriteSystem);
        _rewriter.Used = Used;
        _rewriter.ModelSeen = ModelSeen;
        return Of(_rewriter, _rewriter.AskAsync(AiPrompt.RewriteMessage(request), ct));
    }

    /// <summary>What went wrong in another session is this one's problem to report.</summary>
    private async Task<string?> Of(ClaudeFixer session, Task<string?> asked)
    {
        try { return await asked; }
        finally { Problem = session.Problem; }
    }

    /// <summary>Requests Dilo couldn't place go to a third session, with the rules for commands.</summary>
    public Task<string?> CommandAsync(CommandRequest request, CancellationToken ct)
    {
        _commander ??= new ClaudeFixer(_exe, Path.Combine(_folder, "command"), _model, _env, AiPrompt.CommandSystem);
        _commander.Used = Used;
        _commander.ModelSeen = ModelSeen;
        return Of(_commander, _commander.AskAsync(AiPrompt.CommandMessage(request), ct));
    }

    /// <summary>One turn of the session: the message in, the answer out.</summary>
    public async Task<string?> AskAsync(string text, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_turns >= TurnsPerSession) Stop();
            EnsureStarted();
            var message = new JsonObject
            {
                ["type"] = "user",
                ["message"] = new JsonObject { ["role"] = "user", ["content"] = text },
            };
            // Never send while an earlier turn is still running: Claude Code answers messages that queue up behind a
            // turn together, in one result, so counting answers would go wrong for good.
            while (_skip > 0)
            {
                await _results!.Reader.ReadAsync(ct);
                _skip--;
            }
            _skip++; // counted before it's sent: once written, an answer is on its way whatever happens next
            _turns++;
            await _process!.StandardInput.WriteLineAsync(message.ToJsonString());
            await _process.StandardInput.FlushAsync(CancellationToken.None);

            var result = await _results!.Reader.ReadAsync(ct);
            _skip--;
            if (result["is_error"]?.GetValue<bool>() == true)
            {
                Problem = Plain(result["result"]?.ToString() ?? result["subtype"]?.ToString());
                return null;
            }
            Problem = null;
            return result["result"]?.ToString();
        }
        catch (ChannelClosedException)
        {
            Problem ??= "Claude Code stopped. Dilo will start it again on the next dictation.";
            Stop();
            return null;
        }
        catch (IOException e)
        {
            Problem = "Claude Code stopped: " + e.Message;
            Stop();
            return null;
        }
        finally { _one.Release(); }
    }

    private void EnsureStarted()
    {
        if (_process is { HasExited: false }) return;
        Stop();
        var promptFile = Path.Combine(_folder, "dilo-rules.txt");
        File.WriteAllText(promptFile, _system);
        var args = new List<string>
        {
            "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--model", _model, "--system-prompt-file", promptFile,
            "--no-session-persistence", "--strict-mcp-config", "--tools", "",
        };
        var p = Process.Start(Cli.Start(_exe, args, _folder, _env)) ?? throw new InvalidOperationException("Claude Code didn't start.");
        var results = Channel.CreateUnbounded<JsonObject>();
        var errors = new System.Text.StringBuilder();
        p.ErrorDataReceived += (_, e) => { if (e.Data is not null && errors.Length < 4000) errors.AppendLine(e.Data); };
        p.BeginErrorReadLine();
        _ = Task.Run(async () =>
        {
            try
            {
                while (await p.StandardOutput.ReadLineAsync() is { } line)
                {
                    if (!line.StartsWith('{')) continue;
                    try
                    {
                        if (JsonNode.Parse(line) is JsonObject ev && ev["type"]?.ToString() == "result")
                        {
                            results.Writer.TryWrite(ev); // the answer first: counting writes a file
                            Count(ev);
                        }
                    }
                    catch (JsonException) { }
                }
            }
            catch (Exception) { }
            if (errors.Length > 0) Problem = Plain(errors.ToString());
            results.Writer.TryComplete();
        });
        _process = p;
        _results = results;
        _turns = 0;
        _skip = 0;
        _costSoFar = 0;
    }

    /// <summary>Reports the tokens a turn used, answered in time or not: they were used either way.</summary>
    private void Count(JsonObject result)
    {
        try
        {
            if (AiModels.FromResult(result, _model) is { } name) ModelSeen?.Invoke(name);
            var total = result["total_cost_usd"] is JsonValue v && v.TryGetValue<double>(out var c) ? c : 0;
            var cost = total >= _costSoFar ? total - _costSoFar : total;
            _costSoFar = total;
            if (TokenCount.FromClaude(result["usage"], cost) is { } count) Used?.Invoke(count);
        }
        catch (Exception) { } // counting must never cost a dictation
    }

    /// <summary>The useful line of an error, short.</summary>
    private static string Plain(string? s)
    {
        s = (s ?? "").Trim();
        var line = s.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "Claude didn't answer.";
        return line.Length > 200 ? line[..200] + "…" : line;
    }

    private void Stop()
    {
        var p = _process;
        _process = null;
        _results = null;
        if (p is null) return;
        // Told to finish here; waited for elsewhere. This can run on the thread that answers the keyboard, which must never wait.
        try { p.StandardInput.Close(); }
        catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception) { }
        _ = Task.Run(() =>
        {
            try { if (!p.WaitForExit(1500)) p.Kill(true); }
            catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or NotSupportedException) { }
            p.Dispose();
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _rewriter?.Dispose();
        _commander?.Dispose();
        Stop();
    }
}

/// <summary>
/// ChatGPT, through the person's own Codex sign-in. Codex starts fresh for each dictation, so it's slower
/// than Claude (a few seconds); Dilo types its own version if Codex takes too long.
/// </summary>
public sealed class CodexFixer(string exe, string folder, IReadOnlyDictionary<string, string>? env = null) : IAiFixer
{
    public string Name => "ChatGPT";
    public string? Problem { get; private set; }

    /// <summary>Told the tokens each call used.</summary>
    public Action<TokenCount>? Used { get; set; }

    public Task<string?> FixAsync(FixRequest request, CancellationToken ct) => AskAsync(AiPrompt.System + "\n\n" + AiPrompt.Message(request), ct);

    public Task<string?> RewriteAsync(RewriteRequest request, CancellationToken ct) =>
        AskAsync(AiPrompt.RewriteSystem + "\n\n" + AiPrompt.RewriteMessage(request), ct);

    public Task<string?> CommandAsync(CommandRequest request, CancellationToken ct) =>
        AskAsync(AiPrompt.CommandSystem + "\n\n" + AiPrompt.CommandMessage(request), ct);

    private async Task<string?> AskAsync(string prompt, CancellationToken ct)
    {
        Problem = null;
        Directory.CreateDirectory(folder);
        string[] args = ["exec", "--json", "--skip-git-repo-check", "--sandbox", "read-only", "-C", folder,
            "-c", "model_reasoning_effort=low", "-"];
        using var p = Process.Start(Cli.Start(exe, args, folder, env)) ?? throw new InvalidOperationException("Codex didn't start.");
        try
        {
            await p.StandardInput.WriteAsync(prompt);
            p.StandardInput.Close();
            string? said = null;
            var errTask = p.StandardError.ReadToEndAsync(ct);
            while (await p.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                if (!line.StartsWith('{')) continue;
                try
                {
                    var ev = JsonNode.Parse(line);
                    var kind = ev?["type"]?.ToString();
                    var item = ev?["item"];
                    if (kind == "item.completed" && item?["type"]?.ToString() == "agent_message") said = item["text"]?.ToString();
                    else if (kind == "turn.completed" && TokenCount.FromCodex(ev?["usage"]) is { } count)
                    {
                        try { Used?.Invoke(count); } catch (Exception) { }
                    }
                    else if (kind is "turn.failed" or "error")
                        Problem = (ev?["error"]?["message"] ?? ev?["message"])?.ToString() ?? "ChatGPT didn't answer.";
                }
                catch (JsonException) { }
            }
            await p.WaitForExitAsync(ct);
            if (said is null && Problem is null) Problem = Short(await errTask) ?? "ChatGPT didn't answer.";
            else if (said is not null) Problem = null;
            return said;
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch (InvalidOperationException) { }
            throw;
        }
    }

    private static string? Short(string s)
    {
        var line = s.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        return line is null ? null : line.Length > 200 ? line[..200] + "…" : line;
    }

    public void Dispose() { }
}
