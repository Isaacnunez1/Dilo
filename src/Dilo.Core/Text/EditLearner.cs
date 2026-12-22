using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>A word (or a few) the person changed by hand after Dilo typed it.</summary>
public sealed record HandFix(string Was, string Now);

/// <summary>
/// Learns from what the person changes by hand. Given what Dilo typed and what stands in the box a little later, it
/// finds the words that were put right: "core bit" retyped as "QoreBit", "claude" given its capital. A sentence that
/// was reworded teaches nothing: only a change that still sounds like what was typed is a correction of the hearing,
/// and only one to a word that isn't an everyday one is worth doing every time.
/// </summary>
public static partial class EditLearner
{
    private const int MostWords = 4000;

    /// <param name="before">The end of the text that stood before what was typed, to tell where it starts.</param>
    /// <param name="typed">What Dilo typed.</param>
    /// <param name="now">The text of the box now.</param>
    public static IReadOnlyList<HandFix> Find(string? before, string typed, string? now)
    {
        var none = Array.Empty<HandFix>();
        if (string.IsNullOrWhiteSpace(typed) || string.IsNullOrWhiteSpace(now)) return none;
        var lead = Words(before ?? "").TakeLast(6).ToList();
        var mine = Words(typed);
        if (mine.Count == 0 || mine.Count > 400) return none;
        var was = lead.Concat(mine).ToList();
        var there = Words(now);
        if (there.Count > MostWords) there = there.TakeLast(MostWords).ToList();
        if (there.Count == 0) return none;

        // The longest run of words the two share, in order.
        var n = was.Count;
        var m = there.Count;
        var table = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                table[i, j] = Same(was[i].Text, there[j].Text) ? table[i + 1, j + 1] + 1 : Math.Max(table[i + 1, j], table[i, j + 1]);
        var pairs = new List<(int I, int J)>();
        for (int i = 0, j = 0; i < n && j < m;)
        {
            if (Same(was[i].Text, there[j].Text) && table[i, j] == table[i + 1, j + 1] + 1) pairs.Add((i++, j++));
            else if (table[i + 1, j] >= table[i, j + 1]) i++;
            else j++;
        }
        // It has to be the same text still, in one place: most of what was typed, not words scattered over a page.
        var kept = pairs.Count(p => p.I >= lead.Count);
        if (kept < Math.Max(1, (int)Math.Ceiling(mine.Count * 0.6)) || pairs.Count < 2) return none;
        var first = pairs.First(p => p.I >= lead.Count);
        if (pairs[^1].J - first.J > mine.Count * 2 + 12) return none;

        var found = new List<HandFix>();
        // A word that only got its capitals: "claude" → "Claude", "qorebit" → "QoreBit".
        foreach (var (i, j) in pairs)
        {
            if (i < lead.Count) continue;
            var (a, b) = (was[i].Text, there[j].Text);
            if (a == b || CommonWords.Has(a) || b.Length < 2) continue;
            var gained = b.Where((c, at) => char.IsUpper(c) && at < a.Length && char.IsLower(a[at])).Any();
            // The first word of a sentence has its capital from where it stands, not from what it is.
            if (gained && (b.Skip(1).Any(char.IsUpper) || !SentenceStart(now!, there[j].At))) found.Add(new HandFix(a, b));
        }
        // Words taken out with others put in their place, between words that stayed.
        for (var k = -1; k < pairs.Count; k++)
        {
            var (i1, j1) = k < 0 ? (-1, -1) : pairs[k];
            var (i2, j2) = k + 1 < pairs.Count ? pairs[k + 1] : (n, m);
            var gone = was.Skip(i1 + 1).Take(i2 - i1 - 1).ToList();
            var put = there.Skip(j1 + 1).Take(j2 - j1 - 1).ToList();
            if (gone.Count == 0 || gone.Count > 3 || i1 + 1 < lead.Count) continue;
            // At the very start nothing stands before it either: only when the box starts with it.
            if (k < 0 && put.Count > gone.Count + 1) continue;
            // At the very end nothing stands after it to say where the new words stop: take as many as went, give or take one.
            if (k + 1 == pairs.Count) put = put.Take(gone.Count + 1).ToList();
            if (put.Count == 0 || put.Count > 4) continue;
            var a = string.Join(" ", gone.Select(w => w.Text));
            var b = string.Join(" ", put.Select(w => w.Text));
            if (k + 1 == pairs.Count && put.Count > 1 && !Alike(a, b))
            {
                // Something written after it may have been swept in: try without the last word.
                b = string.Join(" ", put.Take(put.Count - 1).Select(w => w.Text));
            }
            if (Worth(a, b)) found.Add(new HandFix(a, b));
        }
        return found.DistinctBy(f => f.Was.ToLowerInvariant()).Take(3).ToList();
    }

    /// <summary>A correction of the hearing, to a word that's worth putting in every time.</summary>
    private static bool Worth(string was, string now)
    {
        if (string.Equals(was, now, StringComparison.OrdinalIgnoreCase)) return false;
        if (!Alike(was, now)) return false;
        // "Their" for "there", "walked" for "walk": right here, wrong elsewhere. The AI gets those from the sentence.
        if (CommonWords.AllOf(now)) return false;
        if (!now.Contains(' ') && !was.Contains(' ') && SameStem(was, now)) return false;
        // Half a word, caught while it was being typed.
        return now.Length >= 3;
    }

    private static bool Alike(string was, string now)
    {
        var (a, b) = (Letters(was), Letters(now));
        if (a.Length < 2 || b.Length < 2) return false;
        if (SoundAlike.SameSound(a, b) || SoundAlike.Score(a, b) >= 0.55 || SoundAlike.Score(b, a) >= 0.55) return true;
        // Short words: a letter or two apart.
        return Math.Max(a.Length, b.Length) >= 4 && SoundAlike.Distance(a, b) <= Math.Max(1, Math.Max(a.Length, b.Length) / 3);
    }

    private static bool SameStem(string a, string b)
    {
        static string Stem(string s) => Ending().Replace(s.ToLowerInvariant(), "");
        return Stem(a) == Stem(b);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string Letters(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static bool SentenceStart(string text, int at)
    {
        var i = Math.Min(at, text.Length) - 1;
        while (i >= 0 && (char.IsWhiteSpace(text[i]) || text[i] is '"' or '“' or '(' or '\'')) i--;
        return i < 0 || text[i] is '.' or '!' or '?' or '\n' or ':';
    }

    private static List<(string Text, int At)> Words(string s) => Word().Matches(s).Select(w => (w.Value.Trim('\'', '’'), w.Index)).Where(w => w.Item1.Length > 0).ToList();

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}'’]*")] private static partial Regex Word();
    [GeneratedRegex(@"(?:'s|’s|ies|es|s|ed|d|ing|ly|y|e)$")] private static partial Regex Ending();
}
