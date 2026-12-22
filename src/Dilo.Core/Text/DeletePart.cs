using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>
/// "Delete the last three words", "delete the whole paragraph", "delete everything from Monday to Friday": works out
/// exactly which part of the text goes, on this PC, without the AI. Only a whole dictation in one of these forms
/// counts, and only if the words it names are really there; otherwise it's words to type.
/// </summary>
public sealed partial record DeletePart
{
    private enum What { Last, First, Range, Between, After, Before, Phrase, Selection }

    private What Kind { get; init; }
    private int Count { get; init; } = 1;
    private string Unit { get; init; } = "";
    /// <summary>What was named, in every way it can be read: where "from A to B" splits (a "to" can be part of what they
    /// named), with and without pointing words, and whether "the highlighted …" means the selection.</summary>
    private IReadOnlyList<End> Ends { get; init; } = [];
    private sealed record End(string From, string To = "", bool FromSelection = false, bool ToSelection = false);
    /// <summary>"Replace X with Y": what goes in its place.</summary>
    private string? With { get; init; }

    /// <summary>It puts other words in place of what it takes out.</summary>
    public bool Replaces => With is not null;
    /// <summary>It's about the highlighted text and nothing else.</summary>
    public bool IsSelection => Kind == What.Selection;

    public static DeletePart? Parse(string heard)
    {
        var t = NotWords().Replace(heard.ToLowerInvariant().Replace('’', '\''), " ");
        t = Spaces().Replace(t, " ").Trim();
        // "Replace cloud with Claude": the new words as they were heard, capitals and all.
        if (Replace().Match(Spaces().Replace(heard, " ").Trim().TrimEnd('.', '!', '?', ' ')) is { Success: true } swap
            && Named(Spaces().Replace(NotWords().Replace(swap.Groups["x"].Value.ToLowerInvariant().Replace('’', '\''), " "), " ")) is { Count: > 0 } old)
            return new DeletePart { Kind = What.Phrase, Ends = old, With = swap.Groups["y"].Value.Trim() };
        if (Lead().Match(t) is not { Success: true } lead) return null;
        var asSaid = t[lead.Length..].Trim();
        t = Polite().Replace(asSaid, "").Trim();
        if (NamesNothing().IsMatch(t)) t = asSaid; // "delete the word please": "please" is the word

        if (Chosen().IsMatch(t)) return new DeletePart { Kind = What.Selection };
        if (LastUnits().Match(t) is { Success: true } last)
            return Number(last.Groups["n"].Value) is { } n and > 0 ? new DeletePart { Kind = What.Last, Count = n, Unit = UnitOf(last.Groups["u"].Value) } : null;
        // "Delete the sentence" is the last one. Not "the letter", which is as likely one in the post.
        if (Whole().Match(t) is { Success: true } whole && UnitOf(whole.Groups["u"].Value) != "character") return new DeletePart { Kind = What.Last, Unit = UnitOf(whole.Groups["u"].Value) };
        if (FirstUnits().Match(t) is { Success: true } first)
            return Number(first.Groups["n"].Value) is { } n and > 0 ? new DeletePart { Kind = What.First, Count = n, Unit = UnitOf(first.Groups["u"].Value) } : null;
        // "Delete two words", "erase a sentence": counted back from the cursor. Not with "drop" or "cut" ("drop a line" is a saying).
        if (Counted().Match(t) is { Success: true } counted && lead.Groups["v"].Value is not ("drop" or "cut" or "cut out" or "clear" or "scratch"))
            return Number(counted.Groups["n"].Value) is { } n and > 0 ? new DeletePart { Kind = What.Last, Count = n, Unit = UnitOf(counted.Groups["u"].Value) } : null;
        if (From().Match(t) is { Success: true } from)
        {
            var rest = from.Groups["r"].Value;
            // "From Monday on": to the end.
            if (Onwards().Match(rest) is { Success: true } on) rest = rest[..on.Index] + " to the end";
            // "Everything starting from Monday": the same.
            else if (from.Groups["open"].Success && !Connector().IsMatch(rest)) rest += " to the end";
            var ends = (from m in Connector().Matches(rest)
                        from head in Ways(rest[..m.Index])
                        from tail in Ways(rest[(m.Index + m.Length)..])
                        where (head.Words.Length > 0 || head.Selection) && (tail.Words.Length > 0 || tail.Selection)
                        select new End(head.Words, tail.Words, head.Selection, tail.Selection)).ToList();
            return ends.Count > 0 ? new DeletePart { Kind = What.Range, Ends = ends } : null;
        }
        if (Between().Match(t) is { Success: true } between)
        {
            var rest = between.Groups["r"].Value;
            var ends = (from m in And().Matches(rest)
                        from head in Ways(rest[..m.Index])
                        from tail in Ways(rest[(m.Index + m.Length)..])
                        where (head.Words.Length > 0 || head.Selection) && (tail.Words.Length > 0 || tail.Selection)
                        select new End(head.Words, tail.Words, head.Selection, tail.Selection)).ToList();
            return ends.Count > 0 ? new DeletePart { Kind = What.Between, Ends = ends } : null;
        }
        if (Beside().Match(t) is { Success: true } beside && Named(beside.Groups["r"].Value) is { Count: > 0 } marks)
            return new DeletePart { Kind = beside.Groups["w"].Value is "before" or "preceding" or "up to" or "until" or "up until" ? What.Before : What.After, Ends = marks };
        if (Word().Match(t) is { Success: true } word && Named(word.Groups["r"].Value) is { Count: > 0 } words) return new DeletePart { Kind = What.Phrase, Ends = words };
        return null;
    }

    /// <summary>What to take out of a text: the stretch from Start to End, and what to put in its place (a capital, a full stop, or nothing).</summary>
    public sealed record Removal(int Start, int End, string Insert);

    /// <summary>It counts back from the cursor ("the last three words"), rather than naming words.</summary>
    public bool CountsUnits => Kind is What.Last or What.First;

    /// <summary>
    /// What goes, in <paramref name="before"/> + <paramref name="selected"/> + <paramref name="after"/> (the text around
    /// the cursor). It looks inside the selection first, then in the text up to the cursor, and for words that were
    /// named also in what follows the cursor. Null when it isn't there.
    /// </summary>
    public Removal? Remove(string before, string selected = "", string after = "", int dictationStart = 0)
    {
        var upTo = before + selected;
        if (Kind == What.Selection) return selected.Length > 0 ? new Removal(before.Length, upTo.Length, "") : null;
        (int, int)? selection = selected.Length > 0 ? (before.Length, upTo.Length) : null;
        if (selected.Length > 0 && !Ends.Any(e => e.FromSelection || e.ToSelection) && Smallest(selected, In(selected)) is { } inside)
            return inside with { Start = inside.Start + before.Length, End = inside.End + before.Length };
        if (Smallest(upTo, In(upTo, dictationStart, selection)) is { } found)
        {
            // Up to the cursor, with more text after it: one space between what's left, not two.
            var twoSpaces = found.Insert.Length == 0 && found.End == upTo.Length && found.Start > 0 && upTo[found.Start - 1] == ' ' && after.StartsWith(' ');
            return twoSpaces ? found with { Start = found.Start - 1 } : found;
        }
        // "From X to the end" and counted units stop at the cursor: what follows it may not all be in sight.
        if (after.Length == 0 || Kind is not (What.Range or What.Between or What.Phrase) || Ends.All(e => IsEnd(e.To) && Kind != What.Phrase)) return null;
        return Smallest(upTo + after, In(upTo + after, dictationStart, selection, upTo.Length));
    }

    /// <summary>Whether any of the words it names stand in the text: then it's a command that missed, not a sentence to type.</summary>
    public bool Mentions(string text) => !CountsUnits && Ends.Any(e =>
        All(text, e.From, Level.Loose).Count > 0 || e.To.Length > 0 && !IsEnd(e.To) && All(text, e.To, Level.Loose).Count > 0);

    /// <summary>The same cut as a stretch to mark and what to type over it, leaving alone the text after it that doesn't change.</summary>
    private static Removal? Smallest(string text, (int Start, string Left)? cut)
    {
        if (cut is not { } c) return null;
        var rest = text.AsSpan(c.Start);
        var same = 0;
        while (same < rest.Length && same < c.Left.Length && rest[^(same + 1)] == c.Left[^(same + 1)]) same++;
        return rest.Length == same && c.Left.Length == same ? null : new Removal(c.Start, text.Length - same, c.Left[..^same]);
    }

    private static bool IsEnd(string to) => to is "the end" or "end" or "here";
    private static bool IsStart(string from) => from is "the start" or "start" or "the beginning" or "beginning" or "here";

    /// <summary>
    /// What goes from <paramref name="text"/> (everything up to the cursor): where the change starts, and what stands
    /// after that point once it's gone. Null when the words named aren't there. "First" and "before" count from
    /// <paramref name="dictationStart"/>, where the last dictation begins.
    /// </summary>
    /// <param name="selection">The selected stretch, for "from the highlighted word to …".</param>
    /// <param name="cursor">Where the cursor is, when the text runs on after it: the words nearest to it are meant.</param>
    public (int Start, string Left)? In(string text, int dictationStart = 0, (int Start, int End)? selection = null, int? cursor = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        dictationStart = Math.Clamp(dictationStart, 0, text.Length);
        switch (Kind)
        {
            case What.Last:
            {
                var starts = Starts(text, Unit);
                if (starts.Count == 0) return null;
                // More than there is: only what's asked for, or nothing.
                return Count > starts.Count ? null : (starts[^Count], "");
            }
            case What.First:
            {
                var part = text[dictationStart..];
                var starts = Starts(part, Unit);
                if (starts.Count < Count) return null;
                var end = starts.Count == Count ? part.Length : starts[Count];
                return Cut(text, dictationStart + starts[0], dictationStart + end);
            }
            case What.Range or What.Between:
                // As said first; then as it sounds; then loosely, since only words that are really there can match.
                foreach (var level in new[] { Level.Exact, Level.Close, Level.Loose })
                    foreach (var e in Ends)
                    {
                        var froms = IsStart(e.From) ? [(dictationStart, dictationStart)] : e.FromSelection && selection is { } s ? [s] : All(text, e.From, level);
                        var tos = IsEnd(e.To) ? [(text.Length, text.Length)] : e.ToSelection && selection is { } t ? [t] : All(text, e.To, level);
                        // The last "from" that has a "to" after it, up to the first such "to": never more than was named.
                        var starts = froms.Where(f => tos.Any(t => t.Start >= f.End)).ToList();
                        if (starts.Count == 0) continue;
                        // With text after the cursor too, the stretch nearest the cursor.
                        var from = cursor is { } c && starts.Where(f => f.Start <= c).ToList() is { Count: > 0 } near ? near[^1] : cursor is null ? starts[^1] : starts[0];
                        var to = tos.First(t => t.Start >= from.End);
                        if (Kind == What.Range) return Cut(text, from.Start, to.End);
                        // "Between A and B": A and B stay.
                        return text[from.End..to.Start].Any(char.IsLetterOrDigit) ? (from.End, " " + text[to.Start..]) : null;
                    }
                return null;
            case What.After:
                return Last(text, cursor) is { } after && text[after.End..].Any(char.IsLetterOrDigit) ? (after.End, "") : null;
            case What.Before:
                return Last(text, cursor) is { } before && before.Start > dictationStart ? Cut(text, dictationStart, before.Start) : null;
            case What.Selection:
                return null;
            default:
                if (Last(text, cursor) is not { } found) return null;
                if (With is null) return Cut(text, found.Start, found.End);
                // A capital where the old words had one to start a sentence.
                var opens = char.IsUpper(text[found.Start]) && (text[..found.Start].TrimEnd(' ') is { } led && (led.Length == 0 || led[^1] is '.' or '!' or '?' or '\n'));
                var put = opens && With.Length > 0 ? char.ToUpperInvariant(With[0]) + With[1..] : With;
                return (found.Start, put + text[found.End..]);
        }
    }

    /// <summary>The last place the one thing named stands (with a cursor in the text: the last one before it, else the first after).</summary>
    private (int Start, int End)? Last(string text, int? cursor)
    {
        foreach (var level in new[] { Level.Exact, Level.Close, Level.Loose })
            foreach (var e in Ends)
            {
                var all = All(text, e.From, level);
                if (all.Count == 0) continue;
                return cursor is { } c && all.Where(f => f.End <= c).ToList() is { Count: > 0 } near ? near[^1] : cursor is null ? all[^1] : all[0];
            }
        return null;
    }

    /// <summary>Takes out a stretch and closes the gap: one space, no stray comma, a capital if a sentence now starts there.</summary>
    private static (int Start, string Left) Cut(string text, int start, int end)
    {
        var rest = text[end..];
        var before = text[..start].TrimEnd(' ');
        var opens = before.Length == 0 || before[^1] is '.' or '!' or '?' or '…' or '\n';
        if (opens)
        {
            rest = rest.TrimStart(' ', ',', ';', ':', '.', '!', '?', '…');
            if (rest.Length > 0 && char.IsLower(rest[0])) rest = char.ToUpperInvariant(rest[0]) + rest[1..];
            return (start, rest);
        }
        if (rest.Length > 0 && rest[0] is '.' or '!' or '?' or ',' or ';' or ':' or '\n')
        {
            var at = before.TrimEnd(',', ';', ':');
            // "red, blue, green" without blue keeps one comma.
            return (at.Length, rest);
        }
        // The last thing in a list: "red, blue, green" without green doesn't end in a comma.
        if (rest.Trim().Length == 0 && before.Length > 0 && before[^1] is ',' or ';') return (before.Length - 1, "");
        return (start, rest.TrimStart(' '));
    }

    /// <summary>Where each word, sentence, line or paragraph starts.</summary>
    private static List<int> Starts(string text, string unit) => unit switch
    {
        "word" => AWord().Matches(text).Select(m => m.Index).ToList(),
        // "Thanks, Dr. Smith." is one sentence: a title or "p.m." doesn't end it.
        "sentence" => ASentence().Matches(text).Where(m => m.Value.Any(char.IsLetterOrDigit) && !Abbreviation().IsMatch(text[..m.Index])).Select(m => m.Index).ToList(),
        // Where blank lines set paragraphs apart, single line breaks don't.
        "paragraph" when text.Trim().Contains("\n\n") => AParagraph().Matches(text).Select(m => m.Index).ToList(),
        "character" => ACharacter().Matches(text).Select(m => m.Index).ToList(),
        _ => ALine().Matches(text).Select(m => m.Index).ToList(),
    };

    private enum Level { Exact, Close, Loose }

    /// <summary>Every place these words stand, in order.</summary>
    private static List<(int Start, int End)> All(string text, string said, Level level)
    {
        var want = said.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = new List<(int, int)>();
        if (want.Length == 0) return found;
        var words = ALetterWord().Matches(text);
        for (var i = 0; i + want.Length <= words.Count; i++)
            if (Enumerable.Range(0, want.Length).All(k => Same(words[i + k].Value, want[k], level)))
                found.Add((words[i].Index, words[i + want.Length - 1].Index + words[i + want.Length - 1].Length));
        return found;
    }

    /// <summary>The engine often writes a word it doesn't know as one it does ("cloud" for "Claude"): close is nearly the same
    /// letters and sound; loose is the same sound, or half the letters, which is enough among the few words that are really there.</summary>
    private static bool Same(string there, string said, Level level)
    {
        there = there.ToLowerInvariant().Replace('’', '\'');
        if (there == said) return true;
        if (level == Level.Exact || said.Length < 4 || there.Length < 3) return false;
        var score = SoundAlike.Score(said, there);
        return score >= 0.8 || level == Level.Loose && (score >= 0.58 || SoundAlike.SameSound(said, there));
    }

    /// <summary>The words as named, and without the words that only point at them: "the highlighted cloud" is also "cloud".</summary>
    private static List<(string Words, bool Selection)> Ways(string named)
    {
        var raw = named.Trim();
        var ways = new List<(string, bool)>();
        if (raw.Length == 0) return ways;
        ways.Add((raw, false));
        if (Pointing().Match(raw) is { Success: true } m)
        {
            var selection = m.Value.Contains("highlighted") || m.Value.Contains("selected");
            if (m.Length < raw.Length) ways.Add((raw[m.Length..], selection));
            else if (selection) ways.Add(("", true)); // "the highlighted part"
        }
        return ways;
    }

    private static List<End> Named(string named) => Ways(named).Where(w => w.Words.Length > 0).Select(w => new End(w.Words)).ToList();

    private static string UnitOf(string s) => s.StartsWith("para") ? "paragraph" : s.StartsWith("sent") ? "sentence" : s.StartsWith("line") ? "line"
        : s.StartsWith("char") || s.StartsWith("letter") ? "character" : "word";

    private static int? Number(string s) => s switch
    {
        "" or "a" or "an" => 1,
        "to" or "too" or "couple" or "couple of" or "a couple" or "a couple of" => 2,
        "tree" or "few" or "a few" => 3,
        "for" => 4,
        _ when int.TryParse(s, out var n) => n <= 200 ? n : null,
        _ => Text.Numbers.Parse(s) is > 0 and <= 200 and var n ? n : null,
    };

    private const string Units = @"(?<u>words?|sentences?|lines?|paragraphs?|para|characters?|letters?)";
    private const string Said = @"(?: (?:that )?i (?:just )?(?:said|wrote|typed|dictated|added))?$";
    // What a stretch is called before "from", "between" and "after": "everything", "the part", "what's".
    private const string AllOf = @"(?:(?:everything|all|anything|the part|the text|the words|the bit|the stuff|the section|text|words)(?: that goes| that is| that's| that comes)? |what's |what is |whatever is |what comes )";

    // "The lead" and "delayed" are what the engine often makes of "delete"; what follows has to fit exactly.
    [GeneratedRegex(@"^(?:(?:okay|ok|" + Phrasing.Dilo + @"|please|now|and|or|then|also) )*(?<v>deleted?|deletes|delayed|dilute|the lead|the leap|the lite|erase|remove|cut(?: out)?|scratch|drop|clear|take out|take away|get rid of|strike(?: out)?|wipe(?: out)?|scrap|backspace) ")]
    private static partial Regex Lead();
    [GeneratedRegex(@"(?: please| now| for me)+$")] private static partial Regex Polite();
    [GeneratedRegex(@"(?:\b(?:Mr|Mrs|Ms|Dr|Prof|St|vs|e\.g|i\.e|a\.m|p\.m|approx)|(?<![\p{L}])[A-HJ-Z])\.\s+$")] private static partial Regex Abbreviation();
    [GeneratedRegex(@"(?:^|\b)(?:the (?:word|words|phrase)|after|before|from|to|until|till|through)$")] private static partial Regex NamesNothing();
    [GeneratedRegex(@"^(?:the |my |those |these |that |this )?(?:very )?(?:last|past|previous|final|lost|prior|latest|most recent) (?:(?<n>couple(?: of)?|\w+(?: \w+)?) )?" + Units + Said)] private static partial Regex LastUnits();
    [GeneratedRegex(@"^(?:the |this |that |my )?(?:whole |entire |full |current )?" + Units + Said)] private static partial Regex Whole();
    [GeneratedRegex(@"^(?:the |my )?(?:very )?first (?:(?<n>couple(?: of)?|\w+) )?" + Units + "$")] private static partial Regex FirstUnits();
    [GeneratedRegex(@"^(?<n>a couple(?: of)?|a few|\w+) " + Units + "(?: back)?$")] private static partial Regex Counted();
    [GeneratedRegex("^" + AllOf + @"?(?:from|(?<open>starting (?:from|at|with)|beginning (?:from|at|with))) (?<r>.+)$")] private static partial Regex From();
    [GeneratedRegex(@" (?:all the way to|up to|up until|up till|down to|through to|right up to|to|until|till|through|thru) ")] private static partial Regex Connector();
    [GeneratedRegex(@" (?:on|onwards?|forwards?|and on|and after|and everything after(?: it| that)?|and what follows)$")] private static partial Regex Onwards();
    [GeneratedRegex("^" + AllOf + @"?(?:in )?between (?<r>.+)$")] private static partial Regex Between();
    [GeneratedRegex(@" and ")] private static partial Regex And();
    [GeneratedRegex(@"^(?:the |my |this |that )?(?:(?:highlighted|selected)(?: (?:text|part|bit|words?|section|stuff|area|sentence|paragraph|line))?|selection|highlight)$|^(?:what's|what is|what i|what i've|whatever is|whatever's|everything that's|everything i|everything|the (?:text|part|words|bit|stuff) (?:i|i've|that's|that is|that i)) (?:highlighted|selected)$")] private static partial Regex Chosen();
    [GeneratedRegex(@"^\W*(?:(?:okay|ok|dilo|please|now|and|then|also)[\s,]+)*(?:(?:replace|substitute) (?:the (?:word|words|phrase) )?(?<x>.+?) (?:with|by) (?:the (?:word|words|phrase) )?(?<y>.+)|(?:change|swap|switch|correct|fix|update) the (?:word|words|phrase) (?<x>.+?) (?:to|with|for|into) (?:the (?:word|words|phrase) )?(?<y>.+)|where it says (?<x>.+?),? (?:put|say|write|make it|change it to) (?<y>.+))$", RegexOptions.IgnoreCase)] private static partial Regex Replace();
    [GeneratedRegex(@"^(?:everything|all|anything|all the words|the words|the text|the rest|the part|the stuff|the bit|what(?:ever)? (?:comes|is|came)|what's)(?: that comes| that's| that is| coming)? (?<w>after|following|past|since|before|preceding|up to|until|up until) (?<r>.+)$")] private static partial Regex Beside();
    [GeneratedRegex(@"^(?:the|that|this) (?:word|words|phrase) (?<r>.+)$|^(?:(?:the|that|this) )?(?:(?:part|bit|text|line|section|words?|one|place|spot) )?(?:that says|that said|which says|where it says|where i said|where i say) (?<r>.+)$")] private static partial Regex Word();
    [GeneratedRegex(@"^(?:(?:the|that|this|word|words|phrase|part|bit|one|highlighted|selected|where it says|where i said|that says) )*(?:the|that|this|word|words|phrase|part|bit|one|highlighted|selected|where it says|where i said|that says)(?: |$)")] private static partial Regex Pointing();
    [GeneratedRegex(@"[^\p{L}\p{N}' ]+")] private static partial Regex NotWords();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"[^\s]*[\p{L}\p{N}][^\s]*")] private static partial Regex AWord();
    [GeneratedRegex(@"[\p{L}\p{N}]+(?:['’][\p{L}\p{N}]+)*")] private static partial Regex ALetterWord();
    [GeneratedRegex(@"[^\s](?:[^\n]*?[.!?…]+[""'”’)]*(?=\s|$)|[^\n]*)")] private static partial Regex ASentence();
    [GeneratedRegex(@"[^\n]*[^\s][^\n]*")] private static partial Regex ALine();
    [GeneratedRegex(@"[^\n]*[^\s](?:[^\n]|\n(?!\s*\n))*")] private static partial Regex AParagraph();
    [GeneratedRegex(@"\S")] private static partial Regex ACharacter();
}
