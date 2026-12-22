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
    public static IReadOnlyList<string> Split(string heard)
    {
        var t = Spaces().Replace(heard, " ").Trim();
        t = Lead().Replace(t, "");
        if (t.Length == 0) return [];

        // The words to type, and what's said before them.
        string? typed = null;
        var enter = false;
        var head = t;
        if (Typing().Match(t) is { Success: true } type)
        {
            head = t[..type.Index];
            typed = type.Groups["t"].Value.Trim();
            if (ThenEnter().Match(typed) is { Success: true } sent)
            {
                typed = typed[..sent.Index].TrimEnd(' ', ',', '.', ';');
                enter = true;
            }
        }
        else if (ThenEnter().Match(t) is { Success: true, Index: > 0 } sent)
        {
            head = t[..sent.Index];
            enter = true;
        }

        var steps = new List<string>();
        foreach (var raw in Clauses().Split(head))
        {
            var clause = raw.Trim(' ', ',', '.', ';', '!', '?');
            clause = Polite().Replace(clause, "").Trim();
            // A pause after "and" leaves it hanging at the end: "go to Chrome and. Open a new tab."
            clause = Regex.Replace(clause, @"(?<=\S)[\s,]+(?:and|then|and then)$", "", RegexOptions.IgnoreCase);
            if (clause.Length == 0) continue;
            foreach (var step in Parts(clause, steps.Count == 0))
            {
                // What doesn't start like a step belongs to the one before: "click Smith, John".
                if (steps.Count > 0 && !Verb().IsMatch(step)) steps[^1] += " " + step;
                else steps.Add(step);
            }
        }
        if (typed is { Length: > 0 }) steps.Add("Type " + typed);
        if (enter) steps.Add("Press enter");
        return steps.Select(s => char.ToUpperInvariant(s[0]) + s[1..]).ToList();
    }

    /// <summary>
    /// "Tell Claude to fix the header": the message for the chat the send key writes to ("Fix the header"), or null when
    /// that isn't what was said. <paramref name="to"/> is the app's name; the engine's spellings of Claude count for it.
    /// </summary>
    public static string? Tell(string heard, string to)
    {
        var name = Regex.Escape(to.Trim());
        if (name.Length == 0) return null;
        if (to.Trim().Equals("claude", StringComparison.OrdinalIgnoreCase)) name = "claude|cloud|clawed|claud|clod|clot|klaud|claude's";
        var m = Regex.Match(heard.Trim(), @"^(?:dilo[\s,]+)?(?:please\s+)?(?:tell|ask|message|text|let|say\s+to|send(?:\s+(?:this|a\s+message))?\s+to)\s+(?:" + name + @")(?:\s+know)?[\s,:.]+(?:(?:to|that)\s+)?(?<t>\S.*)$",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!m.Success) return null;
        var text = m.Groups["t"].Value.Trim();
        return text.Length < 2 ? null : char.ToUpperInvariant(text[0]) + text[1..];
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

    private const string Verbs =
        @"go|open|launch|start|switch|click|double click|right click|left click|press|hit|push|tap|type|write|dictate|scroll|close|minimi[sz]e|maximi[sz]e|restore|show|hide|search|google|find|look up|select|pick|choose|focus|pull up|bring up|take me|get me|jump|head|navigate|new|next|previous|last|delete|remove|erase|clear|replace|undo|redo|scratch|copy|cut|paste|save|refresh|reload|zoom|stop|enter|send|page|snap|make|rewrite|fix|capitali[sz]e|translate|shorten|summari[sz]e";

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"^(?:(?:hey|ok|okay)[, ]+)?(?:dilo[,.!]?\s+)?(?:(?:can|could|would|will) you (?:please )?|please |i want (?:you )?to |i need you to )?", RegexOptions.IgnoreCase)]
    private static partial Regex Lead();
    [GeneratedRegex(@"^(?:and then|and|then|next|after that|now|also|please)\s+|\s+(?:please|for me|now)$", RegexOptions.IgnoreCase)]
    private static partial Regex Polite();
    [GeneratedRegex(@"^(?:" + Verbs + @")\b", RegexOptions.IgnoreCase)]
    private static partial Regex Verb();

    // "…and type hello", "…. Type hello", "… in type hello" (and misheard), "…chat type hello".
    [GeneratedRegex(@"(?:^|[.,;!?]\s*|\s+(?:and then|and|then|in|an|end|n)\s+|(?<=\b(?:chat|box|field|bar|window|tab|conversation|thread|channel))\s+)(?:(?:and then|and|then|in)\s+)?(?:type|typed|tight|dictate|write(?: down)?)(?: in| out)?(?: the words?)?[\s,:]+(?<t>\S.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Typing();
    [GeneratedRegex(@"(?:^|[\s,.;!?]+)(?:(?:and then|and|then)\s+)?(?:(?:press|hit|push)\s+(?:the\s+)?enter(?:\s+key)?|send\s+(?:it|that|the message))[\s.!]*$", RegexOptions.IgnoreCase)]
    private static partial Regex ThenEnter();
    // Where one step ends and the next starts: a full stop or comma, or "and"/"then" before a word that starts a step.
    [GeneratedRegex(@"[.;!?]+\s+|,\s+|\s+(?:and then|then|and)\s+(?=(?:" + Verbs + @"|to the|to my|into|in the|on the)\b)", RegexOptions.IgnoreCase)]
    private static partial Regex Clauses();
    [GeneratedRegex(@"^(?:in|on|inside|with|using)\s+(?<a>(?!the\b)[\p{L}\p{N}][\p{L}\p{N} .'-]{0,30})$", RegexOptions.IgnoreCase)]
    private static partial Regex InApp();
    [GeneratedRegex(@"^(?:(?:go|going|and|then)\s+)*(?:to|into|onto|in|on)\s+(?<x>(?:the|my|a)\s+\S.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex Onward();
    [GeneratedRegex(@"^(?<c>.+\b(?:chat|conversation|channel|thread|project))\s+(?:in|on|inside|of|from)\s+(?<a>(?!the\b)\S.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex ChatIn();
    // "The chat with Sam in Slack": only before a name, which the engine writes with a capital.
    [GeneratedRegex(@"^(?<c>.*\b(?:chat|conversation|channel|thread|project)\b.+?)\s+(?:in|on|inside|from)\s+(?<a>\p{Lu}[\p{L}\p{N}]*(?: \p{Lu}[\p{L}\p{N}]*)?)$")]
    private static partial Regex ChatWithIn();
    [GeneratedRegex(@"^(?<a>(?:go to|go on|open|launch|switch to|pull up|bring up)\s+(?!the\b)[\p{L}\p{N}][\p{L}\p{N} .'-]{0,30}?)\s+(?:and\s+)?(?:go\s+)?(?:to|into|in|on)\s+(?<x>(?:the|my)\s+.+\b(?:chat|conversation|channel|thread|project|tab|page|folder))$", RegexOptions.IgnoreCase)]
    private static partial Regex GoThenTo();
}
