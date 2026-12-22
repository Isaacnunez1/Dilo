using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>Something on the screen (or an app, or a window) that can be named.</summary>
/// <param name="Kind">What it is, as people call it: "button", "link", "box", "tab"…</param>
public sealed record Named(string Name, string Kind = "", bool OnScreen = true);

/// <summary>Which things match what was said. <see cref="Sure"/> is false when it only sounds a bit alike: ask first.</summary>
public sealed record NameMatches(IReadOnlyList<int> Indexes, bool Sure)
{
    public static readonly NameMatches None = new([], false);
}

/// <summary>Finds "send" among "Send message", "Send a tip", "Settings"…: exact names first, then names that start with
/// the words, then names that contain them, then sound-alikes. Everything equally good is returned, so the person can choose.</summary>
public static partial class NameMatch
{
    /// <param name="startsOnly">Only names that are, or start with, what was said: for words that may not be a command at all.</param>
    public static NameMatches Find(string said, IReadOnlyList<Named> things, bool soundAlikes = true, bool startsOnly = false)
    {
        if (startsOnly)
        {
            var words = Words(said);
            var (rest, sort) = SplitKind(words);
            if (words.Length == 0) return NameMatches.None;
            return Search(words, things, null, false, true) is { Indexes.Count: > 0 } first ? first
                : sort is not null && rest.Length > 0 ? Search(rest, things, sort, false, true) : NameMatches.None;
        }
        var whole = Words(said);
        if (whole.Length == 0) return NameMatches.None;
        // The whole of what was said first ("sign in button" may be its name), then without the "button".
        var direct = Search(whole, things, null, soundAlikes: false);
        if (direct.Indexes.Count > 0) return direct;
        var (bare, kind) = SplitKind(whole);
        if (kind is not null)
        {
            var ofKind = bare.Length == 0
                ? Prefer(things, Enumerable.Range(0, things.Count).Where(i => things[i].Kind == kind).ToList(), true)
                : Search(bare, things, kind, soundAlikes);
            if (ofKind.Indexes.Count > 0) return ofKind;
            if (bare.Length > 0 && Search(bare, things, null, soundAlikes) is { Indexes.Count: > 0 } any) return any;
        }
        return soundAlikes ? Search(whole, things, null, true) : NameMatches.None;
    }

    private static NameMatches Search(string[] said, IReadOnlyList<Named> things, string? kind, bool soundAlikes, bool startsOnly = false, bool inner = true)
    {
        var levels = new List<int>[3] { [], [], [] };
        var close = new List<(int Index, double Score)>();
        var joined = string.Concat(said);
        for (var i = 0; i < things.Count; i++)
        {
            if (kind is not null && things[i].Kind != kind) continue;
            var name = Words(things[i].Name);
            if (name.Length == 0) continue;
            if (string.Concat(name) == joined) levels[0].Add(i);
            else if (name.Length > said.Length && name.Take(said.Length).SequenceEqual(said)) levels[1].Add(i);
            else if (startsOnly) continue;
            else if (inner && Contains(name, said)) levels[2].Add(i);
            else if (soundAlikes && Alike(joined, name, said.Length) is >= 0.7 and var score) close.Add((i, score));
        }
        foreach (var level in levels)
            if (level.Count > 0) return Prefer(things, level, true);
        if (close.Count == 0) return NameMatches.None;
        var best = close.Max(c => c.Score);
        return Prefer(things, close.Where(c => c.Score >= best - 0.03).Select(c => c.Index).ToList(), best >= 0.97);
    }

    /// <summary>What can be seen comes before what's scrolled out of sight.</summary>
    private static NameMatches Prefer(IReadOnlyList<Named> things, List<int> found, bool sure)
    {
        var seen = found.Where(i => things[i].OnScreen).ToList();
        return new NameMatches(seen.Count > 0 ? seen : found, sure);
    }

    private static bool Contains(string[] name, string[] said)
    {
        for (var at = 1; at + said.Length <= name.Length; at++)
            if (name.Skip(at).Take(said.Length).SequenceEqual(said)) return true;
        return said.Length > 1 && said.All(name.Contains);
    }

    /// <summary>How alike it sounds to the whole name, or to its first words.</summary>
    private static double Alike(string said, string[] name, int words)
    {
        var best = SoundAlike.Score(said, string.Concat(name));
        for (var n = Math.Max(1, words - 1); n <= Math.Min(name.Length, words + 1); n++)
            best = Math.Max(best, SoundAlike.Score(said, string.Concat(name.Take(n))) - 0.02);
        return best;
    }

    private static (string[] Bare, string? Kind) SplitKind(string[] words)
    {
        var last = words[^1];
        var kind = last switch
        {
            "button" => "button", "link" => "link", "tab" => "tab", "menu" => "menu", "checkbox" => "checkbox",
            "box" or "field" or "bar" or "input" => "box",
            _ => null,
        };
        if (kind is null) return (words, null);
        var bare = words[..^1];
        if (kind == "box" && bare.Length > 0 && bare[^1] is "text" or "check") { if (bare[^1] == "check") kind = "checkbox"; bare = bare[..^1]; }
        return (bare, kind);
    }

    private static string[] Words(string s) =>
        WordsOf().Matches(s.ToLowerInvariant().Replace("’", "").Replace("'", "").Replace("&", " and ")).Select(m => m.Value)
            .Select(w => w == "okay" ? "ok" : Numbers.Parse(w) is { } n && !char.IsDigit(w[0]) ? n.ToString() : w).ToArray();

    /// <summary>
    /// The installed app that was named. "Chrome" is Google Chrome, not Chrome Remote Desktop: the maker's name in
    /// front doesn't count. With <paramref name="exactly"/>, only a name that is, or starts with, what was said.
    /// </summary>
    /// <summary>An app's name without its maker's: "Chrome", "Photoshop 2025".</summary>
    public static string Bare(string app) => Maker().Replace(app, "");

    public static NameMatches FindApp(string said, IReadOnlyList<string> names, bool exactly = false)
    {
        var bare = names.Select(n => new Named(Maker().Replace(n, ""))).ToList();
        var full = names.Select(n => new Named(n)).ToList();
        foreach (var list in new[] { bare, full })
        {
            // The whole name first, then names that start with it.
            var whole = Words(said);
            var same = Enumerable.Range(0, list.Count).Where(i => Words(list[i].Name).SequenceEqual(whole)).ToList();
            if (same.Count > 0) return new NameMatches(same, true);
        }
        foreach (var list in new[] { bare, full })
            if (Find(said, list, soundAlikes: false, startsOnly: true) is { Indexes.Count: > 0 } starts) return starts;
        if (exactly) return NameMatches.None;
        // Misheard a little ("calculater"); never just one word out of a longer name ("store" isn't Microsoft Store).
        var close = Search(Words(said), bare, null, soundAlikes: true, startsOnly: false, inner: false);
        return close.Sure || close.Indexes.Count == 1 ? close : NameMatches.None;
    }

    [GeneratedRegex(@"^(?:Microsoft|Google|Adobe|Windows|Apple|Mozilla) (?=\S)", RegexOptions.IgnoreCase)] private static partial Regex Maker();

    [GeneratedRegex(@"[\p{L}\p{N}]+")] private static partial Regex WordsOf();
}
