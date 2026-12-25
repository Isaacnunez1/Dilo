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
    /// <param name="handsFree">Said with the command key or in hands-free: it's a command for sure, so it may come wrapped in
    /// "can you", "I want to", "go ahead and", and in looser words. The dictation key takes only the plain forms.</param>
    /// <param name="openMic">Heard by a microphone that's always on (hands-free), with nothing said to Dilo just before: it
    /// may be talk in the room, a phone call or a video. Only a whole phrase that is plainly an order counts (see
    /// <see cref="OpenMic"/>), or one said to Dilo by name. Hands-free passes false while it's being talked to: right
    /// after a command or some typing, or with numbers on the screen.</param>
    public static VoiceCommand Parse(string heard, IReadOnlyCollection<string>? ownWords = null, bool marksShown = false, bool handsFree = false, bool switcher = false,
        VoiceCommand? again = null, bool openMic = false)
    {
        // Nobody says a command this long, and the patterns are slow on pages of text.
        if (heard.Length > 600) return VoiceCommand.None;
        if (openMic) return OpenMic.Parse(heard, ownWords, marksShown, switcher, again);
        if (handsFree) heard = Phrasing.Bare(heard);
        var plain = Plain(heard);
        if (plain.Length == 0) return VoiceCommand.None;
        var go = NavigationParser.Parse(heard, marksShown, handsFree, switcher);
        if (go is { Kind: NavKind.Number or NavKind.Hide or NavKind.Type } || switcher && go is { Kind: NavKind.Window } && go.Target.StartsWith("switcher ", StringComparison.Ordinal)) return new VoiceCommand(CommandKind.Navigate, heard, go);
        if (again is not null && Repeats.Parse(heard, again) is { } more) return more;
        if (SpokenMarks.Alone(heard, asked: handsFree) is { } mark) return new VoiceCommand(CommandKind.Mark, mark);
        if (UndoAlone().IsMatch(plain) || handsFree && UndoMore().IsMatch(plain)) return new VoiceCommand(CommandKind.Undo);
        // A bare "delete" is the Delete key: what's highlighted, or what was just said.
        if (Scratch().IsMatch(plain) || plain == "delete" && !handsFree || handsFree && ScratchMore().IsMatch(plain)) return new VoiceCommand(CommandKind.ScratchThat);
        if (ClearAll().IsMatch(plain) || handsFree && ClearMore().IsMatch(plain)) return new VoiceCommand(CommandKind.ClearAll);
        if (DeletePart.Parse(heard) is not null) return new VoiceCommand(CommandKind.Delete, heard);
        if (EnterAlone().IsMatch(plain) || handsFree && EnterMore().IsMatch(plain) || SoundsLikeEnter(plain, ownWords)) return new VoiceCommand(CommandKind.Enter);
        if (TabAlone().IsMatch(plain)) return new VoiceCommand(CommandKind.Tab);
        var words = plain.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        // With the dictation key, "delete tomorrow morning" and "change Monday to Tuesday" are about the words just
        // written: people read out what should go. It only counts if those words stand in the text; if not, it's a
        // sentence and is typed ("Remove the old files and restart the service").
        if (!handsFree)
        {
            if (words <= MostWords && Corrected(heard) is { } swapped && DeletePart.Parse(swapped) is not null) return new VoiceCommand(CommandKind.Delete, swapped);
            if (DeletePart.Parse(heard, bare: true) is not null) return new VoiceCommand(CommandKind.Delete, heard);
        }
        if (go is not null) return new VoiceCommand(CommandKind.Navigate, heard, go);
        if (words < 2 || words > MostWords) return VoiceCommand.None;
        // "Make the text more formal", "fix it": with the command key "the text" is "it", and a bare "fix it" is meant.
        if (Rewrite().IsMatch(plain) || handsFree && (Rewrite().IsMatch(TheText().Replace(plain, "${v} it")) || RewriteMore().IsMatch(plain)))
            return new VoiceCommand(CommandKind.Rewrite, Instruction(heard));
        // "Change Monday to Tuesday", "delete Monday": said as a command, they're about the words in the text.
        if (handsFree && Reworded(heard) is { } reworded && DeletePart.Parse(reworded) is not null) return new VoiceCommand(CommandKind.Delete, reworded);
        return VoiceCommand.None;
    }

    /// <summary>Whether a phrase is said to Dilo by name ("Dilo, close it", "Hey Dillow, another window"): then it's for Dilo however it's put.</summary>
    public static bool SaidToDilo(string heard) => OpenMic.ByName(heard);

    /// <summary>
    /// A looser way of asking for a change in the text, put in the words <see cref="DeletePart"/> reads: "change Monday to
    /// Tuesday" is "Replace Monday with Tuesday", "delete Monday" is "Delete the words Monday". Null when it's neither.
    /// </summary>
    private static string? Reworded(string heard)
    {
        var t = Spaces().Replace(heard, " ").Trim().TrimEnd('.', '!', '?', ' ');
        t = Sorry().Replace(t, "");
        if (SwapSaid().Match(t) is { Success: true } swap) return $"Replace {swap.Groups["x"].Value} with {swap.Groups["y"].Value}";
        if (CorrectionSaid().Match(t) is { Success: true } meant) return $"Replace {meant.Groups["x"].Value} with {meant.Groups["y"].Value}";
        if (DeleteSaid().Match(t) is { Success: true } gone) return "Delete the words " + gone.Groups["x"].Value;
        return null;
    }

    /// <summary>
    /// The same while dictating, where most of what's said is words to type: only the ways of putting a correction
    /// that are rarely a sentence ("change Monday to Tuesday", "I said Henderson, not Anderson").
    /// </summary>
    private static string? Corrected(string heard)
    {
        var t = Spaces().Replace(heard, " ").Trim().TrimEnd('.', '!', '?', ' ');
        t = Sorry().Replace(t, "");
        var m = CorrectionSaid().Match(t);
        if (!m.Success) m = ChangeSaid().Match(t);
        return m.Success ? $"Replace {m.Groups["x"].Value.Trim(' ', ',')} with {m.Groups["y"].Value.Trim(' ', ',')}" : null;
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
        static int Number(string n) => n switch { "a" or "an" or "one" or "1" => 1, "to" or "too" or "a couple" or "a couple of" or "couple" => 2, "a few" or "few" => 3, "for" => 4, _ => Numbers.Parse(n) ?? 1 };
        var count = m.Groups["bn"].Success ? Number(m.Groups["bn"].Value.ToLowerInvariant()) + 1
            : m.Groups["p"].Success || m.Groups["b"].Success ? 2
            : m.Groups["n"].Success ? Number(m.Groups["n"].Value.ToLowerInvariant())
            : m.Groups["s"].Success ? Number(m.Groups["s"].Value.ToLowerInvariant()) + 1
            : m.Groups["t"].Success ? (m.Groups["t"].Value.ToLowerInvariant() is var t && t == "twice" ? 2 : Number(t.Split(' ')[0]))
            : 1;
        return new string('\n', Math.Clamp(count, 1, 8));
    }

    [GeneratedRegex(@"^(?:(?:hey |ok |okay )?" + Phrasing.Dilo + @" |okay |ok )")] private static partial Regex Lead();

    private const string Polite = @"(?: please| now| for me)*";
    private const string EnterKey = @"(?:enter|inter|center|entre)";
    [GeneratedRegex(@"^(?:(?:press |hit |push )(?:the )?" + EnterKey + @"(?: key)?|(?:the )?enter(?: key)?|presenter|send(?: it| that| this)?|send (?:the )?message|answer|term|in turn|entre|inter)(?: please| now)?$")]
    private static partial Regex EnterAlone();
    // With the command key: "tap return", "send it off", "submit it", "send the reply".
    [GeneratedRegex(@"^(?:(?:press|hit|push|tap|strike|click|do) (?:the |an? )?(?:" + EnterKey + @"|return)(?: key| button)?|(?:the )?return(?: key)?|(?:send|submit|post)(?: (?:it|that|this|them))?(?: off| away| through| over)?|(?:send|submit|post) (?:the |this |that |my )?(?:message|text|reply|email|chat|prompt|response|form|comment|note))" + Polite + "$")]
    private static partial Regex EnterMore();
    [GeneratedRegex(@"^(?:(?:press|hit|push|tap) )?(?:the )?tab(?: key)?(?: over| forward| once)?(?: please)?$|^(?:(?:go|move|jump|skip|tab|hop)(?: on| over| ahead)? (?:to )?)?(?:the )?next (?:field|box|input|text box|text field|cell|blank)(?: please)?$")]
    private static partial Regex TabAlone();
    [GeneratedRegex(@"^(?:no |oops |oh |actually |wait |sorry |please )*(?:undo|undue)(?: (?:that|it|this|again|(?:the |that |my )?last(?: (?:one|change|rewrite|thing|action|edit|step|command|bit|part))?|(?:the|that) (?:change|rewrite|edit)|what (?:you|i) (?:just )?did))?" + Polite + @"$|^(?:revert|reverse) (?:that|it|this|(?:the|that) (?:last )?change)" + Polite + "$")]
    private static partial Regex UndoAlone();
    // Said as a sentence these could be words ("Take that back!"), so only with the command key.
    [GeneratedRegex(@"^(?:take (?:that|it) back|put (?:that|it) back(?: (?:the way|how) it was)?|change (?:that|it) back|(?:bring|get) (?:that|it) back|undo undo|go back to (?:the way|how) it was|i didn't mean (?:that|to do that))" + Polite + "$")]
    private static partial Regex UndoMore();
    [GeneratedRegex(@"[\s,;:]*\b(?:(?:(?:and then|and|then) )?(?<!\b(?:to|not|don't|don’t|never|you|can|could|should|must|just|always) )(?:(?:press|hit|push|tap) (?:the )?(?:enter|inter|return)(?: key)?|press center)(?: please| now)?|(?<=(?:^|[.!?…])\s*)presenter|(?<=[.!?]\s+)enter)[\s.!?]*$", RegexOptions.IgnoreCase)]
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
    [GeneratedRegex(@"^(?:(?:hey,? |ok,? |okay,? )?" + Phrasing.Dilo + @"|okay|ok)[,.!]?\s+", RegexOptions.IgnoreCase)] private static partial Regex LeadSaid();

    // Everything in the box. "The box" only with "clear" and the like: "delete the box" is a sentence.
    private const string AllOfIt = @"all|everything|it all|all of it|all of this|all of that|all (?:the |of the |this |of this |my )?text|the (?:whole|entire) (?:box|text|message|thing|field|draft|reply)|the (?:text|message)|everything (?:i|i've|i have) (?:wrote|written|typed|said|dictated)|everything (?:here|in (?:the|this) (?:box|field))";
    [GeneratedRegex(@"^(?:(?:delete|clear|erase|remove|wipe|get rid of) (?:" + AllOfIt + @")|(?:clear|wipe|empty) (?:out )?(?:the|this) (?:text ?box|text field|box|field|input)|(?:clear|wipe) (?:it all|everything|all of it) out|clear all|select (?:all|everything) and (?:delete|clear|erase|remove)(?: it)?|start over)" + Polite + "$")]
    private static partial Regex ClearAll();
    // "Start again" and "start from the top" are also what one says to a person, or writes to one: only with the command key.
    [GeneratedRegex(@"^(?:start (?:again|fresh|from scratch|from the (?:beginning|top|start))|clear (?:it|this|that)(?: out)?|(?:wipe|empty) (?:this|that)(?: out)?|(?:scrap|trash|nuke|toss) (?:it all|everything|all of it|the whole thing)|clean slate|blank slate)" + Polite + "$")]
    private static partial Regex ClearMore();

    private const string N = "two|2|three|3|four|4|five|5|six|6|seven|7|eight|8";
    private const string AskFor = @"(?:(?:leave|add|insert|put|put in|give me|make|i need|i want|start|begin) )";
    /// <summary>A whole dictation that's only a line break, as the engine tends to mishear one said on its own.</summary>
    [GeneratedRegex(@"^(?:(?:go|move|jump|skip) (?:down )?to (?:the |a )?|" + AskFor + @"(?:a |on a )?)?(?:new|next|knew|no|nu|neck)\s?(?:(?<p>paragraphs?|para)|(?<n>" + N + @"|to|too|for) (?:new |blank |empty )?lines|(?<n>" + N + @") (?:new |blank |empty )?line|(?:to )?lines?|slide|lime)(?: please)?$"
        + @"|^(?<n>" + N + @") (?:new|next|blank|empty) lines?$"
        + @"|^(?:new|next) lines? (?<t>twice|(?:" + N + @") times)$"
        + @"|^(?:go |move |jump |skip )?down (?<n>a|one|1|" + N + @") lines?$|^(?:go |move |jump |skip )?(?<n>a|one|1|" + N + @") lines? down$"
        + @"|^skip (?<s>a|one|1|a couple(?: of)?|a few|" + N + @") lines?$"
        + @"|^" + AskFor + @"?(?:a |an |one |(?<bn>a couple(?: of)?|a few|" + N + @") )?(?<b>blank|empty) lines?(?: here)?$"
        + @"|^" + AskFor + @"?(?:a |one |(?<t>" + N + @") )?line ?breaks?$"
        + @"|^" + AskFor + @"?(?:a |one )?(?<p>paragraph) break$"
        + @"|^(?:leave|add|put in|insert) (?<b>some|a little|a bit of|a little bit of|more) (?:space|room|breathing room|white ?space)(?: here)?$")]
    private static partial Regex BreakAlone();

    // What was last said: "that", "the last one", "what I just said".
    private const string LastSaid = @"that|this|it|at|dat|(?:the|that|my) last (?:one|thing|bit|part|dictation)|(?:the |that )?last (?:thing|bit|part) (?:that )?i (?:just )?(?:said|wrote|typed|dictated)|what i (?:just )?(?:said|wrote|typed|dictated)|(?:the |my )?last dictation";
    [GeneratedRegex(@"^(?:no |oops |oh |actually |wait |sorry |please )*(?:(?:scratch(?:ed)?|scrap|strike|delete|erase|remove) (?:" + LastSaid + @")|cancel that)" + Polite + "$")]
    private static partial Regex Scratch();
    // "Forget it" and "never mind" are said all day; only the long forms count, and only with the command key.
    [GeneratedRegex(@"^(?:(?:wipe|nix|get rid of|take out|toss|trash) (?!it\b)(?:" + LastSaid + @")|take (?:that|this) (?:out|away|off)|(?:forget|ignore|disregard|never ?mind|skip) (?:(?:the |that |my )?last (?:one|thing|bit|part|dictation)|(?:the last (?:thing|bit|part) |what )i (?:just )?(?:said|wrote|typed|dictated)))" + Polite + "$")]
    private static partial Regex ScratchMore();

    // What a rewrite is about: "it", or a part of the text named plainly enough that nobody would dictate it.
    private const string It = @"(?:it|that|this|them|these|those|the (?:last|previous|whole|entire) (?:sentence|paragraph|message|line)|the (?:selected|highlighted) (?:text|part|bit|sentence|paragraph|words)|the selection|what i (?:just )?(?:said|wrote|typed)|my last (?:sentence|message|paragraph))";
    [GeneratedRegex(@"^(?:make " + It + "|rewrite " + It + "|rephrase " + It + "|reword " + It + "|paraphrase " + It + "|turn " + It + " into|change " + It + " (?:to|into)|convert " + It + " (?:to|into)|translate " + It + "|summari[sz]e " + It + "|sum " + It + " up|shorten " + It + "|lengthen " + It + "|condense " + It
        + "|fix the (?:grammar|spelling|punctuation|typos?|capitali[sz]ation)|clean " + It + " up|clean up " + It + "|format " + It + "|put " + It + " (?:in|into|as)|capitali[sz]e " + It + "|uppercase " + It + "|lowercase " + It
        + "|(?:simplify|polish|proofread|correct|expand|tidy|soften|tighten|punctuate) " + It + "|(?:expand|elaborate) on " + It + "|tone " + It + " down|(?:spell|write) " + It + @" out)\b")]
    private static partial Regex Rewrite();
    // With the command key "the text", "my message" and "the paragraph" are what "it" is.
    [GeneratedRegex(@"^(?<v>make|rewrite|rephrase|reword|paraphrase|turn|change|convert|translate|summari[sz]e|sum|shorten|lengthen|condense|clean|clean up|format|put|capitali[sz]e|uppercase|lowercase|simplify|polish|proofread|correct|expand|tidy|soften|tighten|punctuate|expand on|elaborate on|tone|spell|write|fix|improve|edit) (?:(?:the|my|this|that) (?:whole |entire |last |first )?(?:text|message|sentence|paragraph|email|reply|draft|note|response|post|wording|writing|thing|line)|all of (?:it|that|this)|everything)\b")]
    private static partial Regex TheText();
    [GeneratedRegex(@"^(?:(?:fix|improve|edit|tidy up|tighten up|polish up|bullet|formali[sz]e) " + It + @"|(?:word|say|phrase|write|put) " + It + @" (?:differently|another way|a different way|better|more \w+|in \w+)|(?:fix|correct|check) (?:the |my |any )(?:grammar|spelling|punctuation|typos?|mistakes|errors|formatting|wording)|add (?:the )?punctuation)\b")]
    private static partial Regex RewriteMore();
    // "Change Monday to Tuesday", "use Tuesday instead of Monday", "instead of Monday say Tuesday": never "it", which is a rewrite.
    [GeneratedRegex(@"^(?:change|swap|switch|correct|fix|update) (?!(?:it|that|this|them|the|my) )(?<x>.{1,60}?) (?:to|into|for|with) (?<y>.{1,80})$|^(?:use|say|put|write|type|make it) (?<y>.{1,80}?) instead of (?<x>.{1,60})$|^instead of (?<x>.{1,60}?),? (?:use|say|put|write|type|make it) (?<y>.{1,80})$", RegexOptions.IgnoreCase)]
    private static partial Regex SwapSaid();
    // "Delete Monday": a word or two named outright. "Delete this file" names a thing, not words, and is left for the AI.
    [GeneratedRegex(@"^(?:delete|erase|remove|take out|get rid of) (?!(?:it|that|this|these|those|the|my|a|an|all|every|everything|some|any|his|her|our|their|your)\b)(?<x>[\p{L}\p{N}'’-]+(?: [\p{L}\p{N}'’-]+){0,3})$", RegexOptions.IgnoreCase)]
    private static partial Regex DeleteSaid();
    // "I said Henderson, not Anderson": what's there is the second, what was meant the first.
    [GeneratedRegex(@"^(?:i (?:said|meant|mean)|(?:it|that) (?:should|was supposed to|is supposed to) (?:be|say)|(?:it|that)'s supposed to (?:be|say)|should be|make (?:it|that)|(?:i )?wanted) (?<y>.{1,80}?),? (?:not|and not|instead of|rather than) (?<x>.{1,60})$", RegexOptions.IgnoreCase)]
    private static partial Regex CorrectionSaid();
    [GeneratedRegex(@"^(?:change|correct) (?!(?:it|that|this|them|the|my|your|our|his|her|their) )(?<x>.{1,60}?) (?:to|into) (?<y>.{1,80})$|^swap (?!(?:it|that|this|them|the|my) )(?<x>.{1,60}?) (?:for|with) (?<y>.{1,80})$|^(?:say|put|write|type|make it) (?<y>.{1,80}?) instead of (?<x>.{1,60})$", RegexOptions.IgnoreCase)]
    private static partial Regex ChangeSaid();
    [GeneratedRegex(@"^(?:(?:no|oops|wait|actually|sorry|oh|uh|um|okay|ok|please|just)[\s,.]+)+", RegexOptions.IgnoreCase)]
    private static partial Regex Sorry();
    // Heard as said, or as the engine often mishears it: "no paragraph", "next line", "new lines"…
    [GeneratedRegex(@"(?<=^|[.!?,;:]\s*)\s*\b(?:(?:new|next) (?<n>" + N + @") (?:new |blank |empty )?lines?|(?<n>" + N + @") (?:new|blank|empty) lines|(?:new|next) lines? (?<t>twice|(?:" + N + @") times)|skip (?<s>a|one|1|" + N + @") lines?|(?:new|no|knew|nu)\s?(?:(?<p>paragraphs?|para)|lines?)|next (?:(?<p>paragraph)|line)|(?<=[.!?]\s*|^\s*)(?:line break|(?<p>paragraph) break|(?:leave |add |insert )?(?:a |an )?(?<b>blank|empty) line)(?=[.!?]|\s*$))\b(?:[.!?,;:]+\s*|\s*$|\s+(?=(?:and|so|then|but|also|this|that|these|the|i|we|you|it|my|our)\b))", RegexOptions.IgnoreCase)]
    private static partial Regex Breaks();
    [GeneratedRegex(@"^\s*(?:no|knew|nu)\b", RegexOptions.IgnoreCase)] private static partial Regex ListedForm();
    [GeneratedRegex(@"^\s*(?:no|new)\b", RegexOptions.IgnoreCase)] private static partial Regex ListGoesOn();
    [GeneratedRegex(@"\b(?:no|new) [\p{L}' ]+,\s*$", RegexOptions.IgnoreCase)] private static partial Regex ListedBefore();
    [GeneratedRegex(@"(\n)([a-z])")] private static partial Regex AfterBreak();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}

/// <summary>
/// The words people put around a command that mean nothing to it ("can you", "please", "go ahead and", "Dilo,"), and the
/// engine's spellings of the app's name. Every command reader uses these, so a new command understands them too.
/// </summary>
internal static partial class Phrasing
{
    /// <summary>The app's name as the engine writes it.</summary>
    public const string Dilo = @"(?:dilo|dillow|dilow|dee lo|deelo|d lo)";

    /// <summary>What comes before a command and isn't part of it. "No" stays in "no more …", which is a command of its own.</summary>
    private const string LeadIns =
        @"hey|hi|hello|yo|ok|okay|alright|all right|so|well|um+|uh+|uhm|erm?|hmm+|ah|oh|now|then|and|also|please|kindly|just|yeah|yes|yep|yup|sure"
        + @"|no(?!\W+more\b)|oops|whoops|sorry|actually|wait|" + Dilo
        + @"|(?:can|could|would|will|won['’]t|can['’]t|couldn['’]t|wouldn['’]t) you(?: (?:please|just|kindly|quickly))*(?: go ahead and)?"
        + @"|i(?: would|['’]d)?(?: just| really)? (?:want|need|like|love)(?: you)? to|i wanna|i(?:['’]m| am) (?:going to|gonna)"
        + @"|let['’]?s|let us|let me|go ahead and|you can|you may|if you (?:could|can|would)(?: (?:please|just))?"
        + @"|do me a favou?r and|why don['’]t you|i said|i told you to";

    /// <summary>
    /// What was said without the lead-in: "Okay Dilo, can you please scroll down" is "scroll down". The rest keeps its
    /// capitals and punctuation. A lead-in with nothing after it ("Okay.") is left alone: it may be an answer.
    /// </summary>
    public static string Bare(string heard) => LeadIn().Match(heard) is { Success: true, Length: > 0 } m ? heard[m.Length..] : heard;

    [GeneratedRegex(@"^[^\p{L}\p{N}]*(?:(?:" + LeadIns + @")(?![\p{L}\p{N}'’])[^\p{L}\p{N}]*)+(?=[\p{L}\p{N}])", RegexOptions.IgnoreCase)]
    private static partial Regex LeadIn();
}

