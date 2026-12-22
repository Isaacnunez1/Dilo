using System.IO.Compression;

namespace Dilo.Core.Text;

/// <summary>
/// An English word list (about 75,000 words, from SCOWL; see EnglishWords.LICENSE.txt). It lets Dilo tell an
/// everyday word ("cloud", "decrease") from a name ("Claude", "Austin") and from a word no dictionary has
/// ("QoreBit", "Corbit"): the last kind is what a speech engine gets wrong the same way every time.
/// </summary>
public static class Lexicon
{
    private static readonly Lazy<(HashSet<string> Ordinary, HashSet<string> Names)> Lists = new(Load);

    private static (HashSet<string>, HashSet<string>) Load()
    {
        var ordinary = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        using var stream = typeof(Lexicon).Assembly.GetManifestResourceStream("Dilo.Core.EnglishWords.txt.gz");
        if (stream is null) return (ordinary, names);
        using var reader = new StreamReader(new GZipStream(stream, CompressionMode.Decompress));
        while (reader.ReadLine() is { } word)
        {
            if (word.Length == 0) continue;
            if (word.Any(char.IsUpper)) names.Add(word.ToLowerInvariant()); else ordinary.Add(word);
        }
        return (ordinary, names);
    }

    private static string Bare(string word) => word.Trim().Trim('.', ',', '!', '?', ';', ':', '"', '“', '”', '\'', '’').Replace('’', '\'').ToLowerInvariant();

    /// <summary>An everyday word, written without a capital in the dictionary ("cloud", "don't").</summary>
    public static bool Ordinary(string word)
    {
        var w = Bare(word);
        if (w.Length == 0) return false;
        if (Lists.Value.Ordinary.Contains(w) || CommonWords.Has(w)) return true;
        // "Don't", "we'll", "client's": the word before the apostrophe.
        var at = w.IndexOf('\'');
        return at > 0 && (Lists.Value.Ordinary.Contains(w[..at]) || w[..at] is "don" or "won" or "can" or "isn" or "aren" or "doesn" or "didn" or "wasn" or "weren" or "couldn" or "shouldn" or "wouldn" or "haven" or "hasn" or "hadn" or "ain");
    }

    /// <summary>A name the dictionary knows, and only as a name ("Claude", "Austin", "Tuesday").</summary>
    public static bool Name(string word) => Bare(word) is { Length: > 0 } w && !Ordinary(w) && Lists.Value.Names.Contains(w);

    /// <summary>A real word of either kind.</summary>
    public static bool Known(string word) => Ordinary(word) || Name(word);

    /// <summary>Every word of it is an everyday one.</summary>
    public static bool AllOrdinary(string words) =>
        words.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } parts && parts.All(Ordinary);
}
