using System.Text;
using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>
/// Tidies what the engine heard before it's typed: no stray spaces, a capital to start, nothing the engine
/// "hears" in silence. Phase 1 only fixes form; fixing misheard words from context comes with the AI step.
/// </summary>
public static partial class TextCleanup
{
    /// <summary>What Whisper sometimes writes for silence or noise. Only dropped when it's the whole piece.</summary>
    private static readonly HashSet<string> Phantoms = new(StringComparer.OrdinalIgnoreCase)
    {
        "[BLANK_AUDIO]", "[ Silence ]", "[silence]", "(silence)", "[Music]", "(music)", "[MUSIC]", "(upbeat music)",
        "[ Inaudible ]", "[inaudible]", "(inaudible)", "[noise]", "(noise)", "[NO SPEECH]", "(no speech)",
        "Thanks for watching!", "Thank you for watching.", ".", "...",
    };

    public static string Clean(IEnumerable<string> pieces)
    {
        var kept = pieces
            .Select(p => Brackets().Replace(p, " ").Trim())
            .Where(p => p.Length > 0 && !Phantoms.Contains(p))
            .ToList();
        // What Whisper writes for silence; as part of more, it's a word someone said.
        if (kept is ["you"]) return "";
        return Tidy(string.Join(" ", kept));
    }

    public static string Clean(string text) => Clean([text]);

    /// <summary>One space between words, none before punctuation, a capital first letter.</summary>
    public static string Tidy(string text)
    {
        var t = Spaces().Replace(text, " ").Trim();
        t = SpaceBeforePunctuation().Replace(t, "$1");
        if (t.Length == 0) return t;
        var first = t.IndexOf(t.FirstOrDefault(char.IsLetter));
        if (first < 0 || !char.IsLower(t[first]) || t[..first].Any(char.IsLetterOrDigit)) return t;
        // Names written in mixed case on purpose ("iPhone", "eBay") stay as they are.
        var end = first;
        while (end < t.Length && char.IsLetter(t[end])) end++;
        if (t[first..end].Any(char.IsUpper)) return t;
        return new StringBuilder(t) { [first] = char.ToUpperInvariant(t[first]) }.ToString();
    }

    /// <summary>The text as it's typed: with a space after it when asked, so the next dictation doesn't stick to it.</summary>
    public static string ForTyping(string text, bool spaceAfter) =>
        text.Length == 0 ? text : spaceAfter && !char.IsWhiteSpace(text[^1]) ? text + " " : text;

    /// <summary>
    /// Whether the text needs a space in front, judging by what's just before the cursor. Some chat boxes drop the
    /// space Dilo leaves after a dictation, so the next one would be glued on ("meeting?Next").
    /// </summary>
    public static bool NeedsSpaceBefore(string? textBefore, string text) =>
        !string.IsNullOrEmpty(textBefore) && text.Length > 0
        && !char.IsWhiteSpace(textBefore[^1]) && "([{\"'“‘/-".IndexOf(textBefore[^1]) < 0
        && !char.IsWhiteSpace(text[0]) && ",.;:!?)]}".IndexOf(text[0]) < 0;

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\s+([,;!?%\]}]|\)(?<!:\))|[.:](?![\p{L})(]))")] private static partial Regex SpaceBeforePunctuation();
    /// <summary>Whisper's sound labels inside a sentence, like "[laughs]" or "(coughs)".</summary>
    [GeneratedRegex(@"\[[^\]]{0,40}\]|\((?:upbeat |soft |dramatic )?(?:music|laughs|laughing|laughter|coughs|coughing|applause|sighs|noise|inaudible|silence|clears throat|no speech)\)", RegexOptions.IgnoreCase)]
    private static partial Regex Brackets();
}
