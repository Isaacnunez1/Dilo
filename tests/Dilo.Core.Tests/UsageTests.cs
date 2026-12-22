using System.Text.Json.Nodes;
using Dilo.Core.Ai;
using Dilo.Core.Storage;

namespace Dilo.Core.Tests;

public sealed class UsageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dilo-usage-" + Guid.NewGuid().ToString("N"));
    private static readonly string Fake = Path.Combine(AppContext.BaseDirectory, "Fakes", "fake_claude.py");

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Claude_and_codex_usage_is_read()
    {
        var claude = TokenCount.FromClaude(JsonNode.Parse("""{"input_tokens":2,"cache_creation_input_tokens":44,"cache_read_input_tokens":3431,"output_tokens":18}"""), 0.0001)!;
        Assert.Equal(46, claude.Input);
        Assert.Equal(3431, claude.Cached);
        Assert.Equal(18, claude.Output);
        Assert.Equal(3495, claude.Total);
        var codex = TokenCount.FromCodex(JsonNode.Parse("""{"input_tokens":5000,"cached_input_tokens":4200,"output_tokens":30}"""))!;
        Assert.Equal(800, codex.Input);
        Assert.Equal(4200, codex.Cached);
        Assert.Null(TokenCount.FromClaude(null));
        Assert.Null(TokenCount.FromClaude(JsonNode.Parse("{}")));
    }

    [Fact]
    public void Days_add_up_and_are_kept()
    {
        var path = Path.Combine(_dir, "usage.json");
        var log = new UsageLog(path);
        var monday = new DateTime(2026, 12, 21, 9, 0, 0); // a Monday
        log.Add("Claude", null, new TokenCount(10, 5, 100, 0.01), monday);
        log.Add("Claude", null, new TokenCount(10, 5, 100, 0.01), monday.AddHours(3));
        log.Add("ChatGPT", "a1", new TokenCount(1, 1, 1), monday);
        log.Add("Claude", null, new TokenCount(1000, 0, 0), monday.AddDays(-1)); // Sunday: last week
        log.Add("Claude", null, new TokenCount(7, 0, 0), monday.AddDays(-30)); // last month

        var again = new UsageLog(path);
        Assert.Equal(4, again.Days.Count);
        var today = again.Today(monday);
        Assert.Equal(3, today.Calls);
        Assert.Equal(233, today.Total);
        Assert.Equal(0.02, today.CostUsd, 6);
        Assert.Equal(233, again.ThisWeek(monday).Total);
        Assert.Equal(1233, again.ThisMonth(monday).Total);
        Assert.Equal(230, again.Since(monday.Date, "Claude").Total);

        again.Clear();
        Assert.Empty(new UsageLog(path).Days);
    }

    [Theory]
    [InlineData(950, "950")]
    [InlineData(12_400, "12k")]
    [InlineData(3_450, "3.5k")]
    [InlineData(3_100_000, "3.1M")]
    public void Counts_read_short(long n, string expected) => Assert.Equal(expected, UsageLog.Short(n));

    [Theory]
    [InlineData(0, 0, "$0.00")]
    [InlineData(2, 0.004, "under $0.01")]
    [InlineData(40, 1.256, "$1.26")]
    [InlineData(3, 0, null)]
    public void Dollars_read_plainly(int calls, double cost, string? expected) =>
        Assert.Equal(expected, UsageLog.Dollars(new UsageTotal(calls, 1, 1, 1, cost)));

    [Fact]
    public void Plan_limits_are_read()
    {
        var claude = PlanLimits.ParseClaude(JsonNode.Parse("""
            {"subscription_type":"max","rate_limits":{"five_hour":{"utilization":12,"resets_at":"2030-01-01T17:30:00Z"},
             "seven_day":{"utilization":41,"utilization_precise":41.46,"resets_at":1893488400},"seven_day_opus":null}}
            """));
        Assert.Equal("Max", claude.Plan);
        Assert.Equal(["Next few hours", "Last 7 days"], claude.Windows.Select(w => w.Label));
        Assert.Equal(41.5, claude.Windows[1].UsedPercent);
        Assert.Equal(new DateTimeOffset(2030, 1, 1, 17, 30, 0, TimeSpan.Zero), claude.Windows[0].Resets);
        Assert.NotNull(claude.Windows[1].Resets);

        var apiKey = PlanLimits.ParseClaude(JsonNode.Parse("""{"subscription_type":null,"rate_limits":null}"""));
        Assert.Empty(apiKey.Windows);
        Assert.Contains("API key", apiKey.Problem);

        var codex = PlanLimits.ParseCodex(JsonNode.Parse("""
            {"rateLimits":{"planType":"plus","primary":{"usedPercent":7,"windowDurationMins":300,"resetsAt":1893488400},
             "secondary":{"usedPercent":63.2,"windowDurationMins":10080}}}
            """));
        Assert.Equal("Plus", codex.Plan);
        Assert.Equal(["Next few hours", "Last 7 days"], codex.Windows.Select(w => w.Label));
        Assert.Equal(63.2, codex.Windows[1].UsedPercent);
    }

    [SkippableFact]
    public async Task Each_claude_turn_is_counted_and_limits_come_back()
    {
        Skip.IfNot(AiTestsPython.Has(), "needs python");
        var counted = new List<TokenCount>();
        using var claude = new ClaudeFixer(Fake, _dir) { Used = c => { lock (counted) counted.Add(c); } };
        await new Polisher().PolishAsync("one no terra", [], claude, TimeSpan.FromSeconds(10));
        await new Polisher().PolishAsync("two", [], claude, TimeSpan.FromSeconds(10));
        await claude.RewriteAsync(new RewriteRequest("three", "Make it more formal"), CancellationToken.None);
        await Task.Delay(200);
        lock (counted)
        {
            Assert.Equal(3, counted.Count);
            Assert.All(counted, c => Assert.Equal(3443, c.Input + c.Cached));
            // The fake's session cost grows 0.0005 a turn: each turn counts only its own.
            Assert.All(counted, c => Assert.Equal(0.0005, c.CostUsd, 6));
        }

        var limits = await PlanLimits.ClaudeAsync(Fake, null, _dir, new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        Assert.Null(limits.Problem);
        Assert.Equal("Max", limits.Plan);
        Assert.Equal(2, limits.Windows.Count);
    }

    [SkippableFact]
    public async Task A_dictation_the_ai_judges_a_command_comes_back_as_one()
    {
        Skip.IfNot(AiTestsPython.Has(), "needs python");
        using var claude = new ClaudeFixer(Fake, _dir);
        var p = await new Polisher().PolishAsync("Could you make that shorter", [], claude, TimeSpan.FromSeconds(10));
        Assert.Equal("make it shorter", p.Command);
        Assert.Null(p.AiProblem);

        var draft = new LiveDraft(new Polisher(), [], claude);
        draft.Update("Could you make that shorter");
        var live = await draft.FinishAsync("Could you make that shorter", TimeSpan.FromSeconds(10));
        Assert.Equal("make it shorter", live.Command);
        Assert.Equal("Could you make that shorter", live.Text);

        var plain = await new Polisher().PolishAsync("Tell no terra hi", [], claude, TimeSpan.FromSeconds(10));
        Assert.Null(plain.Command);
    }

    [Theory]
    [InlineData("COMMAND: make it shorter", "make it shorter")]
    [InlineData("  command: Delete the last sentence.  ", "Delete the last sentence")]
    [InlineData("<<<COMMAND: undo that>>>", "undo that")]
    [InlineData("Make it shorter.", null)]
    [InlineData("COMMAND:", null)]
    [InlineData(null, null)]
    public void A_command_answer_is_read(string? answer, string? expected) => Assert.Equal(expected, AiGuard.CommandIn(answer));
}

internal static class AiTestsPython
{
    public static bool Has()
    {
        try
        {
            using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(OperatingSystem.IsWindows() ? "python" : "python3", "--version")
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
            p!.WaitForExit(10000);
            return p.ExitCode == 0;
        }
        catch (Exception) { return false; }
    }
}
