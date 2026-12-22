using System.Text;
using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>A change Dilo made to what the engine wrote, for the recent-dictations list.</summary>
public sealed record Fix(string Heard, string Became);

/// <summary>
/// Puts the person's own words (names, products, jargon) in place of what sounds like them, on the PC and
/// instantly: "no terra" → "Noctera", "core bit" → "QoreBit". Deliberately careful: a replacement needs the
/// letters and the sound to be close, so ordinary words are left alone. The AI step catches the harder cases.
/// </summary>
public static partial class SoundAlike
{
    private const double Threshold = 0.8;

    /// <param name="keep">Words the person put back after Dilo changed them: these stay as said.</param>
    public static (string Text, IReadOnlyList<Fix> Fixes) Apply(string text, IEnumerable<string> words, IReadOnlyCollection<string>? keep = null)
    {
        var terms = words.Select(w => w.Trim()).Where(w => w.Length >= 3).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(w => w.Length).ToList();
        var fixes = new List<Fix>();
        if (terms.Count == 0 || text.Length == 0) return (text, fixes);

        var tokens = Tokens().Matches(text).Cast<Match>().ToList();
        var result = new StringBuilder();
        var at = 0;      // position in text copied so far
        var i = 0;
        while (i < tokens.Count)
        {
            var best = (Len: 0, Term: "", Score: 0.0);
            foreach (var term in terms)
            {
                var termWords = term.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
                for (var n = 1; n <= Math.Min(3, tokens.Count - i); n++)
                {
                    // A window may run at most one word longer or shorter than the term itself.
                    if (Math.Abs(n - termWords) > 1) continue;
                    var said = tokens.Skip(i).Take(n).Select(t => t.Groups["w"].Value).ToList();
                    var window = string.Concat(said);
                    var score = Score(window, term);
                    // Everyday words ("a fine", "tiny") aren't a name misheard, unless they are the name letter for letter.
                    if (score < 0.97 && said.All(CommonWords.Has)) continue;
                    if (keep is not null && keep.Contains(string.Join(" ", said), StringComparer.OrdinalIgnoreCase)) continue;
                    if (score > best.Score && score >= Threshold) best = (n, term, score);
                }
            }
            if (best.Len == 0) { i++; continue; }

            var first = tokens[i];
            var last = tokens[i + best.Len - 1];
            var start = first.Groups["w"].Index;
            var end = last.Groups["w"].Index + last.Groups["w"].Length;
            var heard = text[start..end];
            if (heard != best.Term)
            {
                result.Append(text, at, start - at).Append(best.Term);
                at = end;
                fixes.Add(new Fix(heard, best.Term));
            }
            i += best.Len;
        }
        result.Append(text, at, text.Length - at);
        return (result.ToString(), fixes);
    }

    /// <summary>The same consonants in the same order: "cloud" and "Claude".</summary>
    public static bool SameSound(string a, string b) => Sound(Letters(a)) is { Length: >= 3 } s && s == Sound(Letters(b));

    /// <summary>0..1: how much what was heard looks and sounds like the term. Same letters ignoring case and spaces = 1.</summary>
    public static double Score(string heard, string term)
    {
        var a = Letters(heard);
        var b = Letters(term);
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1;
        if (b.Length < 4 || a.Length < 3) return 0; // short words: only an exact match counts
        var letters = Similarity(a, b);
        var sound = Similarity(Sound(a), Sound(b));
        // Both must be close; sound counts a bit more.
        return Math.Min(letters + 0.1, 0.4 * letters + 0.6 * sound);
    }

    private static string Letters(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>A rough sound key: similar consonants made the same, vowels after the first letter dropped, doubles merged.</summary>
    public static string Sound(string letters)
    {
        var s = letters.ToLowerInvariant()
            .Replace("ph", "f").Replace("ck", "k").Replace("qu", "k").Replace("x", "ks").Replace("wh", "w");
        var b = new StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i] switch
            {
                'c' or 'q' or 'g' => 'k',
                'z' => 's',
                'v' => 'f',
                'd' => 't',
                'b' => 'p',
                'y' => 'i',
                _ => s[i],
            };
            if (i > 0 && "aeiou".Contains(c)) continue;
            if (b.Length > 0 && b[^1] == c) continue;
            b.Append(c);
        }
        return b.ToString();
    }

    private static double Similarity(string a, string b) => 1 - (double)Distance(a, b) / Math.Max(a.Length, b.Length);

    public static int Distance(string a, string b)
    {
        var d = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) d[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            var prev = d[0];
            d[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var temp = d[j];
                d[j] = Math.Min(Math.Min(d[j] + 1, d[j - 1] + 1), prev + (a[i - 1] == b[j - 1] ? 0 : 1));
                prev = temp;
            }
        }
        return d[b.Length];
    }

    /// <summary>A word (letters, digits, apostrophes, inner hyphens) and what follows it.</summary>
    [GeneratedRegex(@"(?<w>[\p{L}\p{N}][\p{L}\p{N}'’\-]*)")]
    private static partial Regex Tokens();
}
