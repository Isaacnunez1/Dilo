using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Dilo.Core.Ai;

/// <summary>
/// The tokens one AI call used. <see cref="Input"/> is new input, <see cref="Cached"/> is input the AI had
/// kept from before (much cheaper), <see cref="Output"/> is what it wrote. <see cref="CostUsd"/> is what the
/// call would cost at API prices, when the AI says (a plan sign-in isn't charged per call).
/// </summary>
public sealed record TokenCount(long Input, long Output, long Cached, double CostUsd = 0)
{
    public long Total => Input + Output + Cached;

    /// <summary>From a Claude Code `result` event's usage (tokens for that turn).</summary>
    public static TokenCount? FromClaude(JsonNode? usage, double costUsd = 0)
    {
        if (usage is not JsonObject u) return null;
        long N(string k) => u[k] is JsonValue v && v.TryGetValue<long>(out var n) ? n : 0;
        var count = new TokenCount(N("input_tokens") + N("cache_creation_input_tokens"), N("output_tokens"), N("cache_read_input_tokens"), costUsd);
        return count.Total > 0 ? count : null;
    }

    /// <summary>From a Codex `turn.completed` event's usage, whose input includes the cached part.</summary>
    public static TokenCount? FromCodex(JsonNode? usage)
    {
        if (usage is not JsonObject u) return null;
        long N(string k) => u[k] is JsonValue v && v.TryGetValue<long>(out var n) ? n : 0;
        var cached = N("cached_input_tokens");
        var count = new TokenCount(Math.Max(0, N("input_tokens") - cached), N("output_tokens"), cached);
        return count.Total > 0 ? count : null;
    }
}

/// <summary>One of a plan's limits: how much of it is used, and when it starts again.</summary>
public sealed record LimitWindow(string Label, double UsedPercent, DateTimeOffset? Resets);

/// <summary>
/// How much of the person's Claude or ChatGPT plan is used, as the AI's own app reports it. Reading it
/// doesn't ask the AI anything, so it uses no tokens.
/// </summary>
public sealed record PlanLimits(string? Plan, IReadOnlyList<LimitWindow> Windows, string? Problem = null)
{
    private static readonly (string Key, string Label)[] ClaudeWindows =
    [
        ("five_hour", "Next few hours"), ("seven_day", "Last 7 days"), ("seven_day_opus", "Last 7 days, Opus"), ("seven_day_sonnet", "Last 7 days, Sonnet"),
    ];

    public static PlanLimits Failed(string problem) => new(null, [], problem);

    /// <summary>The answer to Claude Code's get_usage request.</summary>
    public static PlanLimits ParseClaude(JsonNode? data)
    {
        var plan = Title(data?["subscription_type"]?.ToString());
        var windows = new List<LimitWindow>();
        if (data?["rate_limits"] is JsonObject limits)
            foreach (var (key, label) in ClaudeWindows)
                if (limits[key] is JsonObject w && Number(w["utilization_precise"] ?? w["utilization"]) is { } used)
                    windows.Add(new LimitWindow(label, Math.Round(used, 1), When(w["resets_at"])));
        return windows.Count > 0 ? new PlanLimits(plan, windows)
            : new PlanLimits(plan, [], plan is null ? "Claude Code doesn't report plan limits for this sign-in (an API key has none)." : "Claude didn't report any limits.");
    }

    /// <summary>The result of Codex's account/rateLimits/read.</summary>
    public static PlanLimits ParseCodex(JsonNode? result)
    {
        var snap = result?["rateLimits"];
        var windows = new List<LimitWindow>();
        foreach (var key in new[] { "primary", "secondary" })
            if (snap?[key] is JsonObject w && Number(w["usedPercent"]) is { } used)
                windows.Add(new LimitWindow(CodexLabel(Number(w["windowDurationMins"])), Math.Round(used, 1), When(w["resetsAt"])));
        var plan = Title(snap?["planType"]?.ToString());
        return windows.Count > 0 ? new PlanLimits(plan, windows) : new PlanLimits(plan, [], "ChatGPT didn't report any limits.");
    }

    private static string CodexLabel(double? minutes) => minutes switch
    {
        null or 0 => "Limit",
        <= 6 * 60 => "Next few hours",
        <= 8 * 24 * 60 => "Last 7 days",
        _ => "This month",
    };

    private static string? Title(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.Replace('_', ' ').ToLowerInvariant());

    private static double? Number(JsonNode? n) =>
        n is JsonValue v && (v.TryGetValue<double>(out var d) || (double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d))) ? d : null;

    /// <summary>A reset time: ISO text, or seconds since 1970.</summary>
    private static DateTimeOffset? When(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<long>(out var secs)) return DateTimeOffset.FromUnixTimeSeconds(secs);
        if (v.TryGetValue<double>(out var dsecs)) return DateTimeOffset.FromUnixTimeSeconds((long)dsecs);
        return DateTimeOffset.TryParse(v.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;
    }

    /// <summary>Asks Claude Code (signed in as the account in <paramref name="env"/>) for the plan's limits.</summary>
    public static async Task<PlanLimits> ClaudeAsync(string exe, IReadOnlyDictionary<string, string>? env, string folder, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        Cli.NoHooks(folder);
        string[] args = ["-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--no-session-persistence", "--strict-mcp-config", "--tools", ""];
        var request = new JsonObject
        {
            ["type"] = "control_request", ["request_id"] = "usage",
            ["request"] = new JsonObject { ["subtype"] = "get_usage", ["skip_behaviors"] = true },
        };
        var answer = await AskAsync(exe, args, folder, env, [request.ToJsonString()],
            ev => ev["type"]?.ToString() == "control_response", ct);
        if (answer is null) return Failed("Claude Code didn't answer.");
        var response = answer["response"];
        if (response?["subtype"]?.ToString() == "error") return Failed("Claude Code: " + response["error"]);
        return ParseClaude(response?["response"]);
    }

    /// <summary>Asks Codex (signed in as the account in <paramref name="env"/>) for the plan's limits.</summary>
    public static async Task<PlanLimits> CodexAsync(string exe, IReadOnlyDictionary<string, string>? env, string folder, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        string[] lines =
        [
            """{"id":0,"method":"initialize","params":{"clientInfo":{"name":"dilo","title":"Dilo","version":"1"}}}""",
            """{"method":"initialized"}""",
            """{"id":1,"method":"account/rateLimits/read"}""",
        ];
        var answer = await AskAsync(exe, ["app-server"], folder, env, lines, ev => ev["id"]?.ToString() == "1", ct);
        if (answer is null) return Failed("Codex didn't answer.");
        if (answer["error"] is { } error)
        {
            var text = error["message"]?.ToString() ?? "";
            return Failed(text.Contains("auth", StringComparison.OrdinalIgnoreCase) ? "Sign in to ChatGPT first." : "Codex: " + text);
        }
        return ParseCodex(answer["result"]);
    }

    private static async Task<JsonObject?> AskAsync(string exe, IEnumerable<string> args, string folder, IReadOnlyDictionary<string, string>? env,
        IEnumerable<string> send, Func<JsonObject, bool> wanted, CancellationToken ct)
    {
        using var p = Process.Start(Cli.Start(exe, args, folder, env));
        if (p is null) return null;
        try
        {
            p.ErrorDataReceived += (_, _) => { };
            p.BeginErrorReadLine();
            foreach (var line in send) await p.StandardInput.WriteLineAsync(line);
            await p.StandardInput.FlushAsync(ct);
            while (await p.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                if (!line.StartsWith('{')) continue;
                try { if (JsonNode.Parse(line) is JsonObject ev && wanted(ev)) return ev; }
                catch (System.Text.Json.JsonException) { }
            }
            return null;
        }
        finally
        {
            try { p.StandardInput.Close(); if (!p.WaitForExit(1500)) p.Kill(true); }
            catch (Exception e) when (e is InvalidOperationException or IOException or System.ComponentModel.Win32Exception) { }
        }
    }
}
