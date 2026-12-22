using System.Text;
using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

public enum CommandKind { None, ScratchThat, Rewrite, Enter, Tab, Undo, ClearAll, Mark, Delete, Navigate }

/// <summary>A dictation that's an instruction to Dilo rather than words to type.</summary>
public sealed record VoiceCommand(CommandKind Kind, string Instruction = "", Navigation? Go = null)
{
    public static readonly VoiceCommand None = new(CommandKind.None);
}

/// <summary>
/// Spots voice commands. A whole dictation that's only "scratch that" removes the last one; a short one that
/// starts like "make it more formal", "rewrite that as a list" or "translate this to Spanish" rewrites the
/// selected text, or the last dictation. Anything longer, or that doesn't start that way, is ordinary words.
/// "New line" and "new paragraph" said on their own between sentences become line breaks.
/// </summary>
public static partial class Commands
{
    /// <summary>A rewrite command is short; a longer dictation that happens to start with "make it" is just words.</summary>
    public const int MostWords = 14;

    /// <param name="again">The command carried out just before, if it's one that can be done again: then "more" or "again" means it.</param>
    public static VoiceCommand Parse(string heard, IReadOnlyCollection<string>? ownWords = null, bool marksShown = false, bool handsFree = false, bool switcher = false,
        VoiceCommand? again = null)
    {
        // Nobody says a command this long, and the patterns are slow on pages of text.
        if (heard.Length > 600) return VoiceCommand.None;
        var plain = Plain(heard);
        if (plain.Length == 0) return VoiceCommand.None;
        var go = NavigationParser.Parse(heard, marksShown, handsFree, switcher);
        if (go is { Kind: NavKind.Number or NavKind.Hide or NavKind.Type } || switcher && go is { Kind: NavKind.Window } && go.Target.StartsWith("switcher ", StringComparison.Ordinal)) return new VoiceCommand(CommandKind.Navigate, heard, go);
        if (again is not null && Repeats.Parse(heard, again) is { } more) return more;
        if (SpokenMarks.Alone(heard) is { } mark) return new VoiceCommand(CommandKind.Mark, mark);
        if (UndoAlone().IsMatch(plain)) return new VoiceCommand(CommandKind.Undo);
        if (Scratch().IsMatch(plain)) return new VoiceCommand(CommandKind.ScratchThat);
        if (ClearAll().IsMatch(plain)) return new VoiceCommand(CommandKind.ClearAll);
        if (DeletePart.Parse(heard) is not null) return new VoiceCommand(CommandKind.Delete, heard);
        if (EnterAlone().IsMatch(plain) || SoundsLikeEnter(plain, ownWords)) return new VoiceCommand(CommandKind.Enter);
        if (TabAlone().IsMatch(plain)) return new VoiceCommand(CommandKind.Tab);
        if (go is not null) return new VoiceCommand(CommandKind.Navigate, heard, go);
        var words = plain.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        if (words < 2 || words > MostWords) return VoiceCommand.None;
        if (Rewrite().IsMatch(plain)) return new VoiceCommand(CommandKind.Rewrite, Instruction(heard));
        return VoiceCommand.None;
    }

    /// <summary>The instruction as said, tidied: "Make it more formal".</summary>
    private static string Instruction(string heard)
    {
        var t = heard.Trim().TrimEnd('.', '!', ' ');
        t = LeadSaid().Replace(t, "");
        return t.Length == 0 ? t : char.ToUpperInvariant(t[0]) + t[1..];
    }

    /// <summary>Lowercase words only, with a leading "Dilo," or "okay," dropped.</summary>
    private static string Plain(string s)
    {
        var b = new StringBuilder();
        foreach (var c in s.ToLowerInvariant()) b.Append(char.IsLetterOrDigit(c) || c == '\'' ? c : ' ');
        var t = Spaces().Replace(b.ToString(), " ").Trim();
        return Lead().Replace(t, "").Trim();
    }

    /// <summary>
    /// A dictation that ends with "press enter" (or "hit enter"): the words before it, to type and then press
    /// Enter, as when sending a chat message. Just "Enter." counts too, as a sentence of its own at the end. Null when it doesn't end that way.
    /// </summary>
    /// <remarks>
    /// The engine often mishears "enter" (hanser, answer, hunter), so where the word stands decides: a sound-alike
    /// counts only as a sentence of its own at the very end, or after "press". The person's own words never do.
    /// </remarks>
    public static string? BeforeEnter(string text, IReadOnlyCollection<string>? ownWords = null)
    {
        var m = EnterAtEnd().Match(text);
        if (!m.Success)
        {
            m = LastSentence().Match(text);
            if (!m.Success || !SoundsLikeEnter(m.Groups["w"].Value, ownWords)) m = AfterPress().Match(text);
            if (!m.Success || !SoundsLikeEnter(m.Groups["w"].Value, ownWords) || m.Value.Contains("press", StringComparison.OrdinalIgnoreCase) && RealWords.Contains(m.Groups["w"].Value.ToLowerInvariant()) && !m.Groups["w"].Value.Equals("center", StringComparison.OrdinalIgnoreCase))
            {
                // After a comma only a word that means nothing there: "a quick, honest, answer" stays, and so does a name.
                m = AfterComma().Match(text);
                if (!m.Success || RealWords.Contains(m.Groups["w"].Value) || !SoundsLikeEnter(m.Groups["w"].Value, ownWords)) return null;
            }
        }
        return text[..m.Index].TrimEnd(' ', ',');
    }

    private static readonly HashSet<string> RealWords = ["answer", "hunter", "under", "hinder", "center", "term", "inter", "entered", "enters"];

    /// <summary>Whether one or two words are what the engine makes of "enter": hanser, answer, hunter, and her…</summary>
    public static bool SoundsLikeEnter(string words, IReadOnlyCollection<string>? ownWords = null)
    {
        var w = Plain(words);
        if (w.Length == 0 || ownWords?.Any(o => Plain(o) == w) == true) return false;
        return EnterSound().IsMatch(w.Replace(" ", "").Replace("'", ""));
    }

    /// <summary>"New line" and "new paragraph", said on their own, as line breaks.</summary>
    public static string LineBreaks(string text)
    {
        if (BreakAlone().Match(Plain(text)) is { Success: true } alone) return Lines(alone);
        var t = Breaks().Replace(text, m =>
        {
            // In a list ("no delays, no lines, no waiting", "a new product, new line, new everything") it's a thing, not a break.
            var listed = text[..m.Index].TrimEnd().EndsWith(',')
                && (ListedForm().IsMatch(m.Value) || ListGoesOn().IsMatch(text[(m.Index + m.Length)..]) || ListedBefore().IsMatch(text[..m.Index]));
            return listed ? m.Value : Lines(m);
        });
        // A sentence after a break starts with a capital.
        t = AfterBreak().Replace(t, m => m.Groups[1].Value + m.Groups[2].Value.ToUpperInvariant());
        return t.Trim(' ');
    }

    /// <summary>
    /// How many lines down a spoken break goes: "new line" one, "new paragraph" two, "next three lines" three (which
    /// leaves two empty lines), "skip a line" two (one empty line).
    /// </summary>
    private static string Lines(Match m)
    {
        static int Number(string n) => n switch { "a" or "one" or "1" => 1, "to" or "too" => 2, "for" => 4, _ => Numbers.Parse(n) ?? 1 };
        var count = m.Groups["p"].Success || m.Groups["b"].Success ? 2
            : m.Groups["n"].Success ? Number(m.Groups["n"].Value.ToLowerInvariant())
            : m.Groups["s"].Success ? Number(m.Groups["s"].Value.ToLowerInvariant()) + 1
            : m.Groups["t"].Success ? (m.Groups["t"].Value.ToLowerInvariant() is var t && t == "twice" ? 2 : Number(t.Split(' ')[0]))
            : 1;
        return new string('\n', Math.Clamp(count, 1, 8));
    }

    [GeneratedRegex(@"^(?:(?:hey |ok |okay )?dilo |okay |ok )")] private static partial Regex Lead();
    [GeneratedRegex(@"^(?:(?:press |hit |push )(?:the )?(?:enter|inter|center|entre)(?: key)?|(?:the )?enter(?: key)?|presenter|send(?: it| that| this)?|send (?:the )?message|answer|term|in turn|entre|inter)(?: please| now)?$")]
    private static partial Regex EnterAlone();
    [GeneratedRegex(@"^(?:press |hit |push )?(?:the )?tab(?: key)?(?: please)?$|^(?:go to (?:the )?)?next (?:field|box)$")]
    private static partial Regex TabAlone();
    [GeneratedRegex(@"^undo(?: that| it| this| the last (?:one|change|rewrite))?(?: please)?$")]
    private static partial Regex UndoAlone();
    [GeneratedRegex(@"[\s,;:]*\b(?:(?<!\b(?:to|not|don't|don’t|never|you|can|could|should|must|just|always) )(?:(?:press|hit|push) (?:the )?(?:enter|inter)(?: key)?|press center)(?: please| now)?|(?<=(?:^|[.!?…])\s*)presenter|(?<=[.!?]\s+)enter)[\s.!?]*$", RegexOptions.IgnoreCase)]
    private static partial Regex EnterAtEnd();
    // An open vowel (perhaps with an h), n, a t/d/s sound, then "er".
    [GeneratedRegex(@"^(?:h?[aeiou]{1,2}n{1,2}(?:t{1,2}|d|s{1,2}|c|z|st|sw|ts|tz|ds|th)h?[aeiou]{1,2}r|entre|center|centre|term|inturn|entered|enters|andso)$")]
    private static partial Regex EnterSound();
    [GeneratedRegex(@"(?<=[.!?…]\s+)(?<w>[\p{L}'’]+(?:[ ,-]+[\p{L}'’]+)?)[\s.!…]*$")]
    private static partial Regex LastSentence();
    [GeneratedRegex(@"[\s,;:]*\b(?<!\b(?:to|not|don't|don’t|never|you|can|could|should|must|just|always) )press (?<w>[\p{L}'’]+(?: [\p{L}'’]+)?)[\s.!…]*$", RegexOptions.IgnoreCase)]
    private static partial Regex AfterPress();
    [GeneratedRegex(@",\s+(?<w>\p{Ll}+)[\s.!…]*$")]
    private static partial Regex AfterComma();
    [GeneratedRegex(@"^(?:(?:hey,? |ok,? |okay,? )?dilo|okay|ok)[,.!]?\s+", RegexOptions.IgnoreCase)] private static partial Regex LeadSaid();
    [GeneratedRegex(@"^(?:(?:delete|clear|erase|remove|wipe) (?:all|everything|it all|all of it|all the text|the whole (?:box|text|message|thing)|the (?:text|message))|select all and (?:delete|clear)(?: it)?|start (?:over|again))(?: please)?$")]
    private static partial Regex ClearAll();
    /// <summary>A whole dictation that's only a line break, as the engine tends to mishear one said on its own.</summary>
    [GeneratedRegex(@"^(?:new|next|knew|no|nu|neck)\s?(?:(?<p>paragraphs?|para)|(?<n>two|2|three|3|four|4|five|5|six|6|to|too|for) (?:new |blank |empty )?lines|(?<n>two|2|three|3|four|4|five|5|six|6) (?:new |blank |empty )?line|(?:to )?lines?|slide|lime|line please)$|^(?<n>two|2|three|3|four|4|five|5|six|6) (?:new|next|blank|empty) lines?$|^(?:new|next) lines? (?<t>twice|(?:two|2|three|3|four|4|five|5|six|6) times)$|^skip (?<s>a|one|1|two|2|three|3|four|4|five|5|six|6) lines?$|^(?:leave |add |insert |put )?(?:a |an |one )?(?<b>blank|empty) line$")]
    private static partial Regex BreakAlone();
    [GeneratedRegex(@"^(?:(?:scratch(?:ed)?|scrap|strike|delete|erase|remove) (?:that|this|it|at|dat|the last one|what i (?:just )?said)|cancel that)(?: please)?$")]
    private static partial Regex Scratch();
    [GeneratedRegex(@"^(?:make (?:it|that|this|them)|rewrite (?:it|that|this)|rephrase (?:it|that|this)|reword (?:it|that|this)|turn (?:it|that|this) into|change (?:it|that|this) (?:to|into)|translate (?:it|that|this)|summari[sz]e (?:it|that|this)|shorten (?:it|that|this)|fix the (?:grammar|spelling)|clean (?:it|that|this) up|format (?:it|that|this)|put (?:it|that|this) (?:in|into|as)|capitali[sz]e (?:it|that|this)|(?:simplify|polish|proofread|correct|expand|tidy|soften|tighten) (?:it|that|this)|expand on (?:it|that|this)|(?:spell|write) (?:it|that|this) out)\b")]
    private static partial Regex Rewrite();
    // Heard as said, or as the engine often mishears it: "no paragraph", "next line", "new lines"…
    [GeneratedRegex(@"(?<=^|[.!?,;:]\s*)\s*\b(?:(?:new|next) (?<n>two|2|three|3|four|4|five|5|six|6) (?:new |blank |empty )?lines?|(?<n>two|2|three|3|four|4|five|5|six|6) (?:new|blank|empty) lines|(?:new|next) lines? (?<t>twice|(?:two|2|three|3|four|4|five|5|six|6) times)|skip (?<s>a|one|1|two|2|three|3|four|4|five|5|six|6) lines?|(?:new|no|knew|nu)\s?(?:(?<p>paragraphs?|para)|lines?)|next (?:(?<p>paragraph)|line))\b(?:[.!?,;:]+\s*|\s*$|\s+(?=(?:and|so|then|but|also|this|that|these|the|i|we|you|it|my|our)\b))", RegexOptions.IgnoreCase)]
    private static partial Regex Breaks();
    [GeneratedRegex(@"^\s*(?:no|knew|nu)\b", RegexOptions.IgnoreCase)] private static partial Regex ListedForm();
    [GeneratedRegex(@"^\s*(?:no|new)\b", RegexOptions.IgnoreCase)] private static partial Regex ListGoesOn();
    [GeneratedRegex(@"\b(?:no|new) [\p{L}' ]+,\s*$", RegexOptions.IgnoreCase)] private static partial Regex ListedBefore();
    [GeneratedRegex(@"(\n)([a-z])")] private static partial Regex AfterBreak();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
