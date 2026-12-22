using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Dilo.Core.Ai;

/// <summary>A Claude model to pick: the name Claude Code knows it by (it uses that model's newest version), and what it's like here.</summary>
public sealed record AiModel(string Id, string Name, string Note);

public static partial class AiModels
{
    public static readonly IReadOnlyList<AiModel> Claude =
    [
        new("haiku", "Haiku", "Recommended. The quickest, and it uses the least of your plan."),
        new("sonnet", "Sonnet", "Bigger than Haiku. Better at tricky sentences, a little slower, and uses more of your plan."),
        new("opus", "Opus", "Bigger still. Slower than Haiku, and uses much more of your plan."),
        new("fable", "Fable", "The biggest. Uses the most of your plan, and not every plan has it."),
    ];

    /// <summary>The model with this id, or Haiku.</summary>
    public static AiModel Find(string? id) => Claude.FirstOrDefault(m => m.Id == id) ?? Claude[0];

    /// <summary>How long to wait: the bigger models get more time, and so does a question that may be a command for Dilo.</summary>
    public static TimeSpan Wait(double seconds, bool biggerModel, string heard)
    {
        var s = Math.Clamp(seconds, 1, 15);
        if (biggerModel) s = Math.Max(s, 5);
        if (MaybeCommand().IsMatch(heard) && heard.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 14) s = Math.Max(s, 6);
        return TimeSpan.FromSeconds(s);
    }

    /// <summary>The model a Claude Code `result` says it used, as people write it: "Haiku 1.2".</summary>
    public static string? FromResult(JsonNode? result, string asked)
    {
        if (result?["modelUsage"] is not JsonObject used || used.Count == 0) return null;
        return Pretty(used.Select(u => u.Key).FirstOrDefault(k => k.Contains(asked, StringComparison.OrdinalIgnoreCase)) ?? used.First().Key);
    }

    public static string Pretty(string id) => Versioned().Match(id) is { Success: true } m
        ? char.ToUpperInvariant(m.Groups["n"].Value[0]) + m.Groups["n"].Value[1..] + " " + m.Groups["v"].Value.Replace('-', '.') : id;

    /// <summary>The model Codex is set to in its config.toml, if it says.</summary>
    public static string? CodexModel(string codexHome)
    {
        try
        {
            foreach (var line in File.ReadLines(Path.Combine(codexHome, "config.toml")))
            {
                if (line.TrimStart().StartsWith('[')) return null; // only the settings before the first section are Codex's own
                if (CodexLine().Match(line) is { Success: true } m) return m.Groups[1].Value;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    [GeneratedRegex(@"^claude-(?<n>[a-z]+)-(?<v>\d{1,2}(?:-\d{1,2})?)(?:-\d{8})?(?:\[.*\])?$")] private static partial Regex Versioned();
    [GeneratedRegex(@"^\s*model\s*=\s*[""']([^""']+)[""']")] private static partial Regex CodexLine();
    [GeneratedRegex(@"^\W*(?:(?:hey|okay|ok|dilo|please)\W+)*(?:(?:can|could|would|will) you|please|i want you to|i need you to|delete|remove|get rid of|take out|change|replace)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MaybeCommand();
}
