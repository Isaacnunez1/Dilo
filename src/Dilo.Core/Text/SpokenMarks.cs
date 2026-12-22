using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>
/// "Question mark" and "exclamation point" said out loud, as the symbols. Where someone talks about the words
/// ("put a question mark there", "the words question mark"), they stay words.
/// </summary>
public static partial class SpokenMarks
{
    /// <summary>These before it make it a thing being talked about.</summary>
    private static readonly HashSet<string> Before = new(StringComparer.OrdinalIgnoreCase)
        { "a", "an", "the", "big", "red", "another", "word", "words", "phrase", "symbol", "no", "extra", "missing",
          "this", "that", "these", "those", "my", "your", "his", "her", "its", "our", "their", "every", "each", "any", "some", "many", "few", "one", "two", "three",
          "of", "with", "without", "use", "using", "remove", "delete", "replace", "huge", "real", "little", "small", "single", "double", "second", "first", "last" };
    /// <summary>These too, when more words follow: "I say question mark and it types something else".</summary>
    private static readonly HashSet<string> BeforeMore = new(StringComparer.OrdinalIgnoreCase)
        { "say", "says", "said", "saying", "type", "types", "typed", "typing", "put", "add", "insert" };
    private static readonly HashSet<string> After = new(StringComparer.OrdinalIgnoreCase)
        { "symbol", "symbols", "key", "button", "sign", "icon", "emoji", "is", "was", "in", "at", "instead", "or", "does", "doesn't", "should", "doing", "by", "of" };

    public static string Apply(string text)
    {
        var t = Mark().Replace(text, m =>
        {
            var said = m.Groups["m"].Value;
            if (NameMark().IsMatch(said)) return m.Value; // "the question Mark asked"
            if (Plural().IsMatch(said)) return m.Value; // "question marks", "question marked": talk about them
            // A mark right after another ("question mark exclamation point") follows the same words.
            var lead = text[..m.Index].TrimEnd();
            var chained = lead.Length < m.Index && AMark().IsMatch(lead);
            var before = chained ? "x" : LastWord().Match(lead).Value;
            var after = FirstWord().Match(text[(m.Index + m.Length)..]).Value;
            if (before.Length == 0 || Before.Contains(before) || After.Contains(after)) return m.Value;
            if (after.Length > 0 && BeforeMore.Contains(before)) return m.Value;
            if (AMarkNext().IsMatch(text[(m.Index + m.Length)..])) return Symbol(said); // "?!"
            return Symbol(said) + (after.Length > 0 ? " \uE000" : "");
        });
        // What follows is a new sentence.
        return NewSentence().Replace(t, m => m.Groups[1].Value.ToUpperInvariant());
    }

    /// <summary>The symbol, when a whole dictation is just "question mark" or "exclamation point"; else null.</summary>
    /// <param name="asked">Said as a command for sure: "add a question mark" and "put an exclamation point there" count too.
    /// In a dictation those may be words for someone else, and stay words.</param>
    public static string? Alone(string text, bool asked = false) => MarkAlone().IsMatch(text) || asked && MarkAsked().IsMatch(text) ? Symbol(text) : null;

    /// <summary>How many characters just before the cursor a mark said on its own replaces: spaces, and one . , ! or ?</summary>
    public static int TailToReplace(string textBefore) => Tail().Match(textBefore).Length;

    private static string Symbol(string said) => said.Contains("excl", StringComparison.OrdinalIgnoreCase) || said.Contains("expl", StringComparison.OrdinalIgnoreCase) ? "!" : "?";

    // As said, and as the engine tends to write them: "question mart", "explanation point", "exclamation-mark".
    private const string Names = @"(?:questions?[\s-]?(?:marks?|mart|marc|marked)|(?:exclamation|explanation)[\s-](?:points?|marks?))";

    [GeneratedRegex(@"[\s,.;:!?…]*\b(?<m>" + Names + @")\b[\s,.;:!?…]*", RegexOptions.IgnoreCase)]
    private static partial Regex Mark();
    [GeneratedRegex(@"^[\s.,]*" + Names + @"(?:[\s,]+please)?[\s.,!?…]*$", RegexOptions.IgnoreCase)]
    private static partial Regex MarkAlone();
    [GeneratedRegex(@"^[\s.,]*(?:(?:add|put|put in|insert|type|make it|end (?:it|that) with|with)[\s,]+)?(?:an?[\s,]+)?" + Names + @"(?:[\s,]+(?:there|here|at the end|on the end|please))*[\s.,!?…]*$", RegexOptions.IgnoreCase)]
    private static partial Regex MarkAsked();
    [GeneratedRegex(@"^questions? M")] private static partial Regex NameMark();
    [GeneratedRegex(@"(?:marks|marked|points)$", RegexOptions.IgnoreCase)] private static partial Regex Plural();
    [GeneratedRegex(Names + @"$", RegexOptions.IgnoreCase)] private static partial Regex AMark();
    [GeneratedRegex(@"^" + Names + @"\b", RegexOptions.IgnoreCase)] private static partial Regex AMarkNext();
    [GeneratedRegex(@"[\p{L}\p{N}'’]+$")] private static partial Regex LastWord();
    [GeneratedRegex(@"^[\p{L}\p{N}'’]+")] private static partial Regex FirstWord();
    [GeneratedRegex(@"\uE000(.?)", RegexOptions.Singleline)] private static partial Regex NewSentence();
    [GeneratedRegex(@"[.,!?]?[ \u00A0]*\z")] private static partial Regex Tail();
}
