namespace Dilo.Core.Text;

/// <summary>Something the person writes often, kept under a few words to say: "my address" types the address.</summary>
public sealed record Snippet(string Cue, string Text);

/// <summary>Saved phrases: said on their own with the dictation key, the cue is replaced by its text, exactly as saved.</summary>
public static class Snippets
{
    private static readonly string[] Asks = ["insert ", "paste ", "add ", "type ", "write ", "put in ", "enter ", "give me ", "use "];

    public static string Norm(string s) => Habits.Norm(s);

    /// <summary>
    /// The snippet these words ask for, or null. Only when the cue is all that was said ("my address", "insert my
    /// address", "paste the address"): inside a sentence the words are just words.
    /// </summary>
    public static Snippet? Find(string said, IReadOnlyList<Snippet>? snippets)
    {
        if (snippets is null || snippets.Count == 0) return null;
        var t = Norm(said);
        if (t.Length == 0 || t.Split(' ').Length > 12) return null;
        var asked = t;
        foreach (var ask in Asks)
            if (t.StartsWith(ask, StringComparison.Ordinal)) { asked = t[ask.Length..]; break; }
        foreach (var s in snippets)
        {
            var cue = Norm(s.Cue);
            if (cue.Length == 0 || s.Text.Length == 0) continue;
            if (t == cue || asked == cue || Bare(asked) == Bare(cue)) return s;
        }
        return null;
    }

    /// <summary>"my address", "the address" and "address" are one cue.</summary>
    private static string Bare(string s) => s.StartsWith("my ", StringComparison.Ordinal) ? s[3..] : s.StartsWith("the ", StringComparison.Ordinal) ? s[4..] : s;

    /// <summary>Why this can't be saved, in plain words; null when it can.</summary>
    public static string? Problem(string cue, string text, IReadOnlyList<Snippet> others)
    {
        var c = Norm(cue);
        if (c.Length == 0) return "Give it a few words to say, like “my address”.";
        if (text.Trim().Length == 0) return "Write what Dilo should type for it.";
        if (c.Split(' ').Length > 6) return "Keep what you say short: up to six words.";
        // One everyday word would be swallowed every time it's dictated on its own.
        if (c.Split(' ').Length == 1 && Lexicon.Ordinary(c)) return $"“{cue.Trim()}” is an everyday word. Use two words, like “my {c}”.";
        if (Commands.Parse(cue).Kind != CommandKind.None) return $"“{cue.Trim()}” is already one of Dilo's commands. Pick other words.";
        if (others.Any(o => Bare(Norm(o.Cue)) == Bare(c))) return "You already have one with these words.";
        return null;
    }
}
