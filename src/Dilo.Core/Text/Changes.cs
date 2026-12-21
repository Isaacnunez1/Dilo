using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>
/// A stretch of the typed text: one word with what follows it (a space, punctuation). <see cref="Heard"/> is set
/// when Dilo or the AI changed it: what the voice engine wrote there instead ("" when the word was added).
/// </summary>
public sealed record Piece(string Text, string? Heard)
{
    public bool Changed => Heard is not null;
    /// <summary>The word itself, without the space or punctuation after it.</summary>
    public string Word => Changes.WordOf(Text);
    /// <summary>What follows the word.</summary>
    public string After => Text[Changes.WordOf(Text).Length..];
}

/// <summary>Lines up what was heard with what was typed, word by word, so changed words can be shown and swapped back.</summary>
public static partial class Changes
{
    /// <summary>The typed text in pieces, with each changed run of words marked with what was heard there.</summary>
    public static IReadOnlyList<Piece> Compare(string heard, string typed)
    {
        var t = Split(typed);
        var h = Split(heard);
        var tk = t.Select(Key).ToArray();
        var hk = h.Select(Key).ToArray();

        // Longest common run of words (case and punctuation ignored), then the gaps between are the changes.
        var lcs = new int[tk.Length + 1, hk.Length + 1];
        for (var i = tk.Length - 1; i >= 0; i--)
            for (var j = hk.Length - 1; j >= 0; j--)
                lcs[i, j] = tk[i] == hk[j] && tk[i].Length > 0 ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        var pieces = new List<Piece>();
        int a = 0, b = 0;
        var gapT = new List<string>();
        var gapH = new List<string>();
        void Flush()
        {
            if (gapT.Count > 0)
            {
                var said = string.Concat(gapH).Trim();
                // The whole changed run is one piece, so it swaps back in one go.
                pieces.Add(new Piece(string.Concat(gapT), said));
            }
            else if (gapH.Count > 0 && pieces.Count > 0)
            {
                // Words the AI dropped: offered back on the word before.
                var prev = pieces[^1];
                pieces[^1] = prev with { Heard = (prev.Heard ?? prev.Word) + " " + string.Concat(gapH).Trim() };
            }
            gapT.Clear();
            gapH.Clear();
        }
        while (a < tk.Length || b < hk.Length)
        {
            if (a < tk.Length && b < hk.Length && tk[a] == hk[b] && tk[a].Length > 0)
            {
                Flush();
                pieces.Add(new Piece(t[a], null));
                a++; b++;
            }
            else if (b >= hk.Length || (a < tk.Length && lcs[a + 1, b] >= lcs[a, b + 1])) gapT.Add(t[a++]);
            else gapH.Add(WordOf(h[b++]) + " ");
        }
        Flush();
        return pieces;
    }

    /// <summary>The text with one piece's words replaced, keeping what followed them.</summary>
    public static string Swap(IReadOnlyList<Piece> pieces, int index, string words)
    {
        var p = pieces[index];
        var after = p.Changed ? Trailing(p.Text) : p.After;
        var replaced = words.Length == 0 ? "" : words + after;
        if (words.Length == 0 && index > 0)
        {
            // Dropping words: keep the punctuation they carried, on the word before.
            var keep = after.TrimStart();
            return string.Concat(pieces.Take(index).Select(x => x.Text)).TrimEnd() + (keep.Length > 0 ? keep : " ") + string.Concat(pieces.Skip(index + 1).Select(x => x.Text));
        }
        return string.Concat(pieces.Take(index).Select(x => x.Text)) + replaced + string.Concat(pieces.Skip(index + 1).Select(x => x.Text));
    }

    /// <summary>The words of a piece without what follows its last word.</summary>
    public static string Words(Piece p) => p.Text[..(p.Text.Length - Trailing(p.Text).Length)];

    private static string Trailing(string s) => TrailingPattern().Match(s).Value;

    internal static string WordOf(string s) => WordPattern().Match(s) is { Success: true, Index: 0 } m ? m.Value : "";

    private static string Key(string token) => new(WordOf(token).ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>Words with what follows each one; anything before the first word sticks to it.</summary>
    public static List<string> Split(string s)
    {
        var list = new List<string>();
        foreach (Match m in TokenPattern().Matches(s)) list.Add(m.Value);
        return list;
    }

    [GeneratedRegex(@"[^\p{L}\p{N}]*[\p{L}\p{N}][\p{L}\p{N}'’\-]*[^\p{L}\p{N}]*|[^\p{L}\p{N}]+$")]
    private static partial Regex TokenPattern();
    [GeneratedRegex(@"^[^\p{L}\p{N}]*[\p{L}\p{N}][\p{L}\p{N}'’\-]*")]
    private static partial Regex WordPattern();
    [GeneratedRegex(@"[^\p{L}\p{N}]*$")]
    private static partial Regex TrailingPattern();
}

/// <summary>What else a word could have been, for the pill's word menu.</summary>
public static class Alternatives
{
    public static IReadOnlyList<string> For(Piece piece, IEnumerable<string> words)
    {
        var current = Changes.Words(piece).Trim();
        var list = new List<string>();
        if (piece.Heard is { Length: > 0 } heard && !Same(heard, current)) list.Add(heard);
        var plain = new string(current.Where(c => char.IsLetterOrDigit(c) || c == ' ' || c == '\'').ToArray()).Trim();
        foreach (var w in words
                     .Select(w => (Word: w, Score: Math.Max(SoundAlike.Score(plain, w), piece.Heard is { } h ? SoundAlike.Score(h, w) : 0)))
                     .Where(x => x.Score >= 0.6)
                     .OrderByDescending(x => x.Score)
                     .Select(x => x.Word))
            if (!Same(w, plain) && !list.Any(x => Same(x, w))) list.Add(w);
        return list.Take(4).ToList();
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
