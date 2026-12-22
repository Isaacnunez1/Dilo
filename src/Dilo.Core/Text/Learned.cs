using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>
/// Something the person corrected: when Dilo hears <see cref="Heard"/>, it types <see cref="Use"/>. When the
/// two are the same, the person put back a word that had been "fixed", so it's kept as said from then on.
/// (The same word with other capitals is a fix like any other: "claude" is typed "Claude".)
/// </summary>
public sealed record LearnedFix(string Heard, string Use)
{
    public bool Keep => string.Equals(Heard, Use, StringComparison.Ordinal);

    /// <summary>
    /// What was heard is an everyday word on its own ("cloud" for "Claude"): sometimes it's the word that was meant
    /// ("upload it to the cloud"). So it isn't swapped everywhere; the AI is told, and picks by the sentence.
    /// A change of capitals only ("claude" to "Claude") is always right.
    /// </summary>
    public bool ByContext => !Keep && !Heard.Contains(' ') && !string.Equals(Heard, Use, StringComparison.OrdinalIgnoreCase) && Lexicon.Ordinary(Heard);
}

/// <summary>Learns from the words the person changes in the pill, and puts the changes in next time.</summary>
public static class Learning
{
    public const int MostKept = 200;

    /// <summary>
    /// Adds what a change in the pill teaches: <paramref name="was"/> (what the engine heard there, or what was
    /// typed if nothing was fixed) should be <paramref name="chosen"/>. Newest first; an older lesson about the
    /// same words is replaced.
    /// </summary>
    public static void Learn(List<LearnedFix> list, string was, string chosen)
    {
        was = Clean(was);
        chosen = chosen.Trim();
        if (was.Length < 2 || chosen.Length == 0 || was.Split(' ').Length > 4) return;
        // "to" corrected to "two" once doesn't make every "to" wrong: the AI still gets it right from the sentence.
        if (!was.Contains(' ') && CommonWords.Has(was) && !string.Equals(was, chosen, StringComparison.OrdinalIgnoreCase)) return;
        list.RemoveAll(f => string.Equals(f.Heard, was, StringComparison.OrdinalIgnoreCase));
        // Changed back: the lesson that put it there was wrong, and goes. Nothing is learned the other way round.
        if (list.RemoveAll(f => !f.Keep && string.Equals(f.Use, was, StringComparison.OrdinalIgnoreCase) && string.Equals(f.Heard, Clean(chosen), StringComparison.OrdinalIgnoreCase)) > 0) return;
        list.Insert(0, new LearnedFix(was, chosen));
        if (list.Count > MostKept) list.RemoveRange(MostKept, list.Count - MostKept);
    }

    /// <summary>The text with what was learned put in (whole words only, any case).</summary>
    public static (string Text, IReadOnlyList<Fix> Fixes) Apply(string text, IEnumerable<LearnedFix> learned)
    {
        var fixes = new List<Fix>();
        foreach (var f in learned.Where(f => !f.Keep && !f.ByContext && f.Heard.Trim().Length > 0 && f.Use.Length > 0).OrderByDescending(f => f.Heard.Length))
        {
            var pattern = new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(f.Heard).Replace(@"\ ", @"\s+") + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase);
            text = pattern.Replace(text, m =>
            {
                var use = f.Use;
                // At the start of a sentence, keep the capital.
                if (char.IsUpper(m.Value[0]) && char.IsLower(use[0]) && SentenceStart(text, m.Index)) use = char.ToUpperInvariant(use[0]) + use[1..];
                if (m.Value != use) fixes.Add(new Fix(m.Value, use));
                return use;
            });
        }
        return (text, fixes);
    }

    private static bool SentenceStart(string text, int at)
    {
        var i = at - 1;
        while (i >= 0 && char.IsWhiteSpace(text[i])) i--;
        return i < 0 || text[i] is '.' or '!' or '?' or '\n';
    }

    private static string Clean(string s) => Regex.Replace(s.Trim().Trim('.', ',', '!', '?', ';', ':', '"', '“', '”'), @"\s+", " ");
}
