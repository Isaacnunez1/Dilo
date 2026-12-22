using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>
/// Breaks one spoken request into the steps it holds, in order: "Go to Claude, to the QoreBit chat and type hello
/// world" is go to Claude, go to the QoreBit chat, type "hello world". Only for what is a command for sure (the
/// command key, hands-free): a dictated sentence is never cut up like this.
/// <para>
/// What comes after "type" is the person's own words and stays in one piece, except a closing "press enter".
/// The engine's usual slips count: "in type" for "and type", a full stop in the middle of the request.
/// </para>
/// </summary>
public static partial class CommandSteps
{
    /// <summary>
    /// The steps in a phrase heard by a microphone that's always on (hands-free), when nobody is plainly talking to Dilo:
    /// only if the whole phrase is an order in plain words (see <see cref="OpenMic"/>), else none. "I want to go home and
    /// open a beer" and "open the door and close the window" are talk in the room.
    /// </summary>
    /// <param name="openMic">False: the steps as the command key reads them.</param>
    public static IReadOnlyList<string> Split(string heard, bool openMic, IReadOnlyCollection<string>? ownWords = null)
    {
        var steps = Split(heard);
        if (!openMic || steps.Count == 0) return steps;
        // By name it's for Dilo however it's put: the steps, if they are steps.
        if (OpenMic.ByName(heard)) return steps.All(s => Commands.Parse(s, ownWords, handsFree: true).Kind != CommandKind.None) ? steps : [];
        // One step: the phrase itself has to be an order.
        if (steps.Count == 1) return Commands.Parse(heard, ownWords, handsFree: true, openMic: true).Kind != CommandKind.None ? steps : [];
        if (OpenMic.Order(heard) is not { } said || !OpenMic.StartsLikeOrder(said)) return [];
        for (var i = 0; i < steps.Count; i++)
            if (OpenMic.Parse(steps[i], ownWords, marksShown: false, switcher: false, again: null, follows: i > 0, step: true).Kind == CommandKind.None) return [];
        // "…and send it" only sends what was typed in the same breath; else Enter has to be asked for by name.
        if (steps[^1] == "Press enter" && !steps[^2].StartsWith("Type ", StringComparison.Ordinal) && !EnterByName().IsMatch(said)) return [];
        return steps;
    }

    public static IReadOnlyList<string> Split(string heard)
    {
        var t = Spaces().Replace(heard, " ").Trim();
        // A run of pauses is one pause.
        t = Pauses().Replace(t, "$1 ");
        t = Phrasing.Bare(t);
        if (t.Length == 0) return [];

        // The words to type, and what's said before them.
        string? typed = null;
        var enter = false;
        var head = t;
        var type = Typing().Match(t);
        // A loose join ("…chat type hello", "…in type hello") only counts after something that reads as a step:
        // "the tab type is wrong" is a sentence.
        while (type.Success && type.Groups["loose"].Success && !StartsAStep(t[..type.Index])) type = Typing().Match(t, type.Index + 1);
        // "In the QoreBit chat in Claude type hello": no "and", but nothing else it can be.
        if (!type.Success && BareTyping().Match(t) is { Success: true } bare && ChatIn().IsMatch(bare.Groups["h"].Value)) type = bare;
        if (type.Success)
        {
            head = type.Groups["h"].Success ? type.Groups["h"].Value : t[..type.Index];
            (typed, enter) = WithoutEnter(type.Groups["t"].Value.Trim());
            // Where the engine wrote the pauses in the request as full stops, the one at the very end is a pause too.
            var pauses = head.TrimEnd(' ', '.', ',', ';').Contains(". ", StringComparison.Ordinal) || PauseAfterType().IsMatch(type.Value);
            if (pauses && typed.EndsWith('.') && typed.AsSpan(0, typed.Length - 1).IndexOfAny('.', '!', '?') < 0) typed = typed[..^1];
        }
        else if (WithoutEnter(t) is (var before, true) && before.Length > 0)
        {
            head = before;
            enter = true;
        }

        // A pause in the middle leaves a word hanging: "To the. Core bit chat." is one thing.
        var clauses = new List<string>();
        foreach (var raw in Clauses().Split(head))
        {
            var clause = raw.Trim(' ', ',', '.', ';', '!', '?');
            // "First, go to Chrome": the "first" is no step.
            if (clause.Length == 0 || Joins().IsMatch(clause)) continue;
            if (clauses.Count > 0 && Hanging().IsMatch(clauses[^1]) && (!Verb().IsMatch(clause) || Describes().IsMatch(clause))) clauses[^1] += " " + clause;
            // "Move it. To the other monitor.": where it goes belongs with what's moved.
            else if (clauses.Count > 0 && Carried().IsMatch(clauses[^1]) && Whereto().IsMatch(clause)) clauses[^1] += " " + clause;
            else clauses.Add(clause);
        }

        var steps = new List<string>();
        foreach (var whole in clauses)
        {
            var clause = Polite().Replace(whole, "").Trim();
            // A pause after "and" leaves it hanging at the end: "go to Chrome and. Open a new tab."
            clause = TrailingAnd().Replace(clause, "");
            clause = Phrasing.Bare(clause);
            if (clause.Length == 0) continue;
            foreach (var step in Parts(clause, steps.Count == 0))
            {
                // What doesn't start like a step belongs to the one before: "click Smith, John".
                if (steps.Count > 0 && !Verb().IsMatch(step)) steps[^1] += " " + step;
                else steps.Add(step);
            }
        }
        // "Open alt tab and go next": what follows moves in the switcher, which isn't open yet when the steps are read.
        for (var i = 0; i + 1 < steps.Count; i++)
        {
            if (NavigationParser.Parse(steps[i], handsFree: true) is not { Kind: NavKind.Window, Target: "switcher" }) continue;
            for (var k = i + 1; k < steps.Count; k++)
            {
                if (NavigationParser.Parse(steps[k], handsFree: true, switcher: true) is not { Kind: NavKind.Window } move || !move.Target.StartsWith("switcher ", StringComparison.Ordinal)) break;
                steps[k] += " in the switcher";
                if (move.Target is "switcher select" or "switcher cancel") break;
            }
        }
        // "Move it to the other monitor and make it bigger": the window, not the words.
        for (var i = 0; i + 1 < steps.Count; i++)
            if (Bigger().IsMatch(steps[i + 1]) && NavigationParser.Parse(steps[i], handsFree: true) is { Kind: NavKind.Window } moved && moved.Target.StartsWith("monitor ", StringComparison.Ordinal))
                steps[i + 1] = "Maximize it";
        if (typed is { Length: > 0 }) steps.Add("Type " + typed);
        if (enter) steps.Add("Press enter");
        return steps.Select(s => char.ToUpperInvariant(s[0]) + s[1..]).ToList();
    }

    /// <summary>
    /// The text without a closing "press enter" or "and send it", and whether there was one. In "type don't press enter"
    /// and "type did you send it" those are words to type: "press" after "don't" or "to", "send it" with no "and" before it.
    /// </summary>
    private static (string Text, bool Enter) WithoutEnter(string text)
    {
        var m = ThenEnter().Match(text);
        if (!m.Success || m.Groups["press"].Success && NotMeant().IsMatch(text[..m.Groups["press"].Index])) return (text, false);
        return (text[..m.Index].TrimEnd(' ', ',', '.', ';'), true);
    }

    private static bool StartsAStep(string head)
    {
        var said = Phrasing.Bare(head.Trim(' ', ',', '.', ';', '!', '?'));
        return Verb().IsMatch(said) || Onward().IsMatch(said) || InPlace().IsMatch(said);
    }

    /// <summary>
    /// "Tell Claude to fix the header": the message for the chat the send key writes to ("Fix the header"), or null when
    /// that isn't what was said. <paramref name="to"/> is the app's name; the engine's spellings of Claude count for it,
    /// but "cloud" and "clot" are words too, so after them it has to go on like a message ("to …", "that …", a pause).
    /// </summary>
    public static string? Tell(string heard, string to)
    {
        var who = to.Trim();
        if (who.Length is 0 or > 60) return null;
        var name = who.Equals("claude", StringComparison.OrdinalIgnoreCase)
            ? @"(?:(?:(?<sure>claude|clawd|claud|klaud|klaude|clawde)|cloud|clawed|clod|clot)(?:['’]s)?(?:\s+code(?=[\s,:.]+(?:to|that)\b|\s*[,:.]))?)"
            : "(?<sure>" + Regex.Escape(who) + ")";
        var said = Phrasing.Bare(heard.Trim());
        var m = Regex.Match(said, @"^(?:(?:tell|ask|message|text|prompt|instruct|remind)\s+" + name + @"|let\s+" + name + @"\s+know|say\s+to\s+" + name
            + @"|send(?:\s+(?:this|that|a\s+message|the\s+following))?\s+to\s+" + name + @"|send\s+" + name + @"\s+(?:a|this)\s+message(?:\s+(?:saying|that\s+says))?"
            + @"|(?<have>have|get)\s+" + name + @"|i\s+(?:want|need|would\s+like|['’]d\s+like)\s+" + name + @"(?=\s+to\b))(?<gap>[\s,:.]+)(?:(?<join>to|that)\s+)?(?<t>\S.*)$",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        // "Claude, run the tests": said to it by name.
        if (!m.Success)
        {
            m = Regex.Match(said, "^" + name + @"[,:]\s+(?<t>\S+\s+\S.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!m.Success || !m.Groups["sure"].Success) return null;
        }
        var text = m.Groups["t"].Value.Trim();
        // "Tell Claude to." after a pause: nothing to send yet.
        if (text.Trim(' ', '.', ',', '!', '?', ':').ToLowerInvariant() is { Length: < 2 } or "to" or "that") return null;
        var goesOn = m.Groups["join"].Success || m.Groups["gap"].Value.Trim().Length > 0 || !m.Groups["gap"].Success;
        // "Get Claude on the phone", "have Claude Code open": talk about it. "Get Claude to …", "have Claude fix the header" are for it.
        if (m.Groups["have"].Success && !m.Groups["join"].Success
            && (m.Groups["have"].Value.Equals("get", StringComparison.OrdinalIgnoreCase) || !text.Contains(' ') || text.StartsWith("code", StringComparison.OrdinalIgnoreCase))) return null;
        // "Have cloud backups ready", "ask cloud support about the invoice": sentences.
        if (!m.Groups["sure"].Success && !goesOn && !(Asks().IsMatch(text) && !m.Groups["have"].Success)) return null;
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>One clause as one or two steps: "go to the QoreBit chat in Claude" is Claude first, then the chat.</summary>
    private static IEnumerable<string> Parts(string clause, bool first)
    {
        // "In Claude" at the start, before the rest.
        if (first && InApp().Match(clause) is { Success: true } inApp)
        {
            yield return "Go to " + inApp.Groups["a"].Value;
            yield break;
        }
        // "To the QoreBit chat", carrying on from "go to Claude".
        if (Onward().Match(clause) is { Success: true } on) clause = "Go to " + on.Groups["x"].Value;

        if ((ChatIn().Match(clause) is { Success: true } chatIn || (chatIn = ChatWithIn().Match(clause)).Success))
        {
            yield return "Go to " + chatIn.Groups["a"].Value;
            yield return chatIn.Groups["c"].Value;
            yield break;
        }
        // "Go to Claude to the QoreBit chat", said in one breath.
        if (GoThenTo().Match(clause) is { Success: true } two)
        {
            yield return two.Groups["a"].Value;
            yield return "Go to " + two.Groups["x"].Value;
            yield break;
        }
        yield return clause;
    }

    // The words a step starts with. "And" only parts two steps before one of these.
    internal const string Verbs =
        @"go|open|launch|start|run|fire up|load|switch|move|click|double click|right click|left click|double tap|press|hit|push|tap|type|write|dictate|scroll|squirrel|scrawl|close|shut|exit|quit|kill|minimi[sz]e|maximi[sz]e|restore|show|hide|search|google|find|look up|look for|select|highlight|pick|choose|focus|pull up|bring up|bring|take me|get me|get rid of|take out|jump|head|navigate|visit|new|next|previous|last|delete|remove|erase|clear|wipe|replace|change|swap|undo|redo|revert|scratch|scrap|strike|copy|cut|paste|save|refresh|reload|zoom|stop|keep|continue|enter|send|submit|page|snap|dock|make|create|add|rewrite|rephrase|reword|fix|capitali[sz]e|translate|shorten|summari[sz]e|turn|cancel|alt tab|alt tap";
    private const string AChat = @"(?:chat|conversation|channel|thread|project)";
    // An app named after "in": "Claude", or "the Claude app".
    private const string AnApp = @"(?:the\s+\S.*\s+app|(?!the\b)\S.*)";

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\b(?:enter|return)\b[^\p{L}\p{N}]*$", RegexOptions.IgnoreCase)] private static partial Regex EnterByName();
    [GeneratedRegex(@"^(?:first|firstly|first of all|second|secondly|finally|lastly|then|and|and then|also|after that|so)$", RegexOptions.IgnoreCase)] private static partial Regex Joins();
    [GeneratedRegex(@"^(?:(?:and|then|now|please|okay|ok)\s+)*(?:move|send|put|throw|drag|bring|shift|push|slide|take|place|snap)\s+(?:it|this|that|(?:the|this|that|my)\s+(?:window|app)|window|\p{Lu}\w*)$", RegexOptions.IgnoreCase)] private static partial Regex Carried();
    [GeneratedRegex(@"^(?:over\s+)?(?:to|onto|on|into)\s+(?:the|my|monitor|screen|display)\b", RegexOptions.IgnoreCase)] private static partial Regex Whereto();
    [GeneratedRegex(@"^make (?:it|this|that|the window) (?:bigger|larger|big|as big as possible)$", RegexOptions.IgnoreCase)] private static partial Regex Bigger();
    [GeneratedRegex(@"([.,;!?])\s+(?:[.,;!?]+\s+)+")] private static partial Regex Pauses();
    [GeneratedRegex(@"^(?:and then|and|then|after that|now|also|please|(?:first|next|finally|lastly)(?=,|\s+(?:go|open|click|type|press|scroll|switch|close|search)\b))[\s,]+|\s+(?:please|for me|now)$", RegexOptions.IgnoreCase)]
    private static partial Regex Polite();
    [GeneratedRegex(@"(?<=\S)[\s,]+(?:and|then|and then)$", RegexOptions.IgnoreCase)]
    private static partial Regex TrailingAnd();
    [GeneratedRegex(@"^(?:" + Verbs + @")\b", RegexOptions.IgnoreCase)]
    private static partial Regex Verb();
    // What can't end a clause: after it, the pause was in the middle of a phrase.
    [GeneratedRegex(@"\b(?:to|the|a|an|my|new|in|on|of|for|with|into|onto|from)$", RegexOptions.IgnoreCase)]
    private static partial Regex Hanging();
    // These start a step ("next tab") and also carry one on ("go to the. Next tab").
    [GeneratedRegex(@"^(?:new|next|previous|last)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Describes();
    [GeneratedRegex(@"^(?:in|on|inside)\s+\S", RegexOptions.IgnoreCase)]
    private static partial Regex InPlace();
    [GeneratedRegex(@"^(?:what|why|how|when|where|who|which|whether|if|for|about)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Asks();

    // "…and type hello", "…. Type hello", "… in type hello" (and misheard), "…chat type hello", "… and say hello".
    [GeneratedRegex(@"(?:^|[.,;!?]\s*|\s+(?:and then|and|then)\s+|(?<loose>\s+(?:in|an|end|n)\s+|(?<=\b(?:chat|box|field|bar|window|tab|conversation|thread|channel))\s+))(?:(?:and then|and|then|in)\s+)?(?:type|typed|tight|dictate|write(?: down)?|(?<=\b(?:and|then|in)\s+)say)(?: in| out)?(?: the words?)?[\s,:.]+(?<t>\S.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Typing();
    [GeneratedRegex(@"^(?<h>.+?)\s+type[\s,:]+(?<t>\S.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex BareTyping();
    [GeneratedRegex(@"^\W*(?:(?:and then|and|then|in)\s+)?(?:type|typed|tight|dictate|write|say)\.\s", RegexOptions.IgnoreCase)]
    private static partial Regex PauseAfterType();
    // "Press enter" closes it anywhere at the end; "send it", "send" and "enter" only after "and", "then" or a pause.
    [GeneratedRegex(@"(?:^|[\s,.;!?]+)(?:(?:and then|and|then)\s+)?(?<press>(?:press|hit|push|tap)\s+(?:the\s+)?(?:enter|return)(?:\s+key)?)[\s.!]*$|(?:^|[,.;!?]\s*|[\s,.;!?]+(?:and then|and|then)\s+)(?:send(?:\s+(?:it|that|this|the message))?|enter|submit(?:\s+it)?|(?:hit|press|click)\s+send)[\s.!]*$", RegexOptions.IgnoreCase)]
    private static partial Regex ThenEnter();
    [GeneratedRegex(@"\b(?:to|not|don't|don’t|never|you|can|could|should|must|just|always)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex NotMeant();
    // Where one step ends and the next starts: a full stop or comma, or "and"/"then" before a word that starts a step.
    [GeneratedRegex(@"[.;!?]+\s+|,\s+|\s+(?:and then|and after that|after that|and also|and finally|and next|then|and)\s+(?=(?:" + Verbs + @"|to the|to my|into|in the|on the)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex Clauses();
    [GeneratedRegex(@"^(?:in|on|inside|with|using)\s+(?<a>the\s+[\p{L}\p{N}][\p{L}\p{N} .'-]{0,30}\s+app|(?!the\b)[\p{L}\p{N}][\p{L}\p{N} .'-]{0,30})$", RegexOptions.IgnoreCase)]
    private static partial Regex InApp();
    [GeneratedRegex(@"^(?:(?:go|going|and|then)\s+)*(?:to|into|onto|in|on)\s+(?<x>(?:the|my|a)\s+\S.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex Onward();
    [GeneratedRegex(@"^(?<c>.+\b" + AChat + @")\s+(?:in|on|inside|of|from)\s+(?<a>" + AnApp + ")$", RegexOptions.IgnoreCase)]
    private static partial Regex ChatIn();
    // "The chat with Sam in Slack": only before a name, which the engine writes with a capital.
    [GeneratedRegex(@"^(?<c>.*\b" + AChat + @"\b.+?)\s+(?:in|on|inside|from)\s+(?<a>\p{Lu}[\p{L}\p{N}]*(?: \p{Lu}[\p{L}\p{N}]*)?)$")]
    private static partial Regex ChatWithIn();
    [GeneratedRegex(@"^(?<a>(?:go to|go on|open|launch|start|switch to|pull up|bring up|jump to|head to|take me to|show me)\s+(?!the\b)[\p{L}\p{N}][\p{L}\p{N} .'-]{0,30}?)\s+(?:and\s+)?(?:go\s+)?(?:to|into|in|on)\s+(?<x>(?:the|my)\s+.+\b(?:chat|conversation|channel|thread|project|tab|page|folder))$", RegexOptions.IgnoreCase)]
    private static partial Regex GoThenTo();
}
