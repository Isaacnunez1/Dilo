using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>
/// "Delete the last three words", "delete the whole paragraph", "delete everything from Monday to Friday": works out
/// exactly which part of the text goes, on this PC, without the AI. Only a whole dictation in one of these forms
/// counts, and only if the words it names are really there; otherwise it's words to type.
/// </summary>
public sealed partial record DeletePart
{
    private enum What { Last, First, Range, After, Before, Phrase }

    private What Kind { get; init; }
    private int Count { get; init; } = 1;
    private string Unit { get; init; } = "";
    /// <summary>The ways to split "from A to B" (a "to" can be part of what they named).</summary>
    private IReadOnlyList<(string From, string To)> Ends { get; init; } = [];

    public static DeletePart? Parse(string heard)
    {
        var t = NotWords().Replace(heard.ToLowerInvariant().Replace('’', '\''), " ");
        t = Spaces().Replace(t, " ").Trim();
        if (Lead().Match(t) is not { Success: true } lead) return null;
        t = Polite().Replace(t[lead.Length..], "").Trim();

        if (LastUnits().Match(t) is { Success: true } last)
            return Number(last.Groups["n"].Value) is { } n and > 0 ? new DeletePart { Kind = What.Last, Count = n, Unit = UnitOf(last.Groups["u"].Value) } : null;
        if (Whole().Match(t) is { Success: true } whole) return new DeletePart { Kind = What.Last, Unit = UnitOf(whole.Groups["u"].Value) };
        if (FirstUnits().Match(t) is { Success: true } first)
            return Number(first.Groups["n"].Value) is { } n and > 0 ? new DeletePart { Kind = What.First, Count = n, Unit = UnitOf(first.Groups["u"].Value) } : null;
        if (From().Match(t) is { Success: true } from)
        {
            var rest = from.Groups["r"].Value;
            var ends = Connector().Matches(rest).Select(m => (Named(rest[..m.Index]), Named(rest[(m.Index + m.Length)..])))
                .Where(e => e.Item1.Length > 0 && e.Item2.Length > 0).ToList();
            return ends.Count > 0 ? new DeletePart { Kind = What.Range, Ends = ends } : null;
        }
        if (Beside().Match(t) is { Success: true } beside && Named(beside.Groups["r"].Value) is { Length: > 0 } mark)
            return new DeletePart { Kind = beside.Groups["w"].Value == "before" ? What.Before : What.After, Ends = [(mark, "")] };
        if (Word().Match(t) is { Success: true } word) return new DeletePart { Kind = What.Phrase, Ends = [(word.Groups["r"].Value, "")] };
        return null;
    }

    /// <summary>
    /// What goes from <paramref name="text"/> (everything up to the cursor): where the change starts, and what stands
    /// after that point once it's gone. Null when the words named aren't there. "First" and "before" count from
    /// <paramref name="dictationStart"/>, where the last dictation begins.
    /// </summary>
    public (int Start, string Left)? In(string text, int dictationStart = 0)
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
            case What.Range:
                foreach (var (from, to) in Ends)
                {
                    var toEnd = to is "the end" or "end" or "here";
                    var end = toEnd ? (text.Length, text.Length) : Find(text, to, text.Length);
                    if (end is not { } b) continue;
                    var start = from is "the start" or "start" or "the beginning" or "beginning" or "here" ? (dictationStart, dictationStart) : Find(text, from, toEnd ? text.Length : b.Item1);
                    if (start is not { } a) continue;
                    return Cut(text, a.Item1, b.Item2);
                }
                return null;
            case What.After:
                return Find(text, Ends[0].From, text.Length) is { } after && text[after.End..].Any(char.IsLetterOrDigit) ? (after.End, "") : null;
            case What.Before:
                return Find(text, Ends[0].From, text.Length) is { } before && before.Start > dictationStart ? Cut(text, dictationStart, before.Start) : null;
            default:
                return Find(text, Ends[0].From, text.Length) is { } found ? Cut(text, found.Start, found.End) : null;
        }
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
        return (start, rest.TrimStart(' '));
    }

    /// <summary>Where each word, sentence, line or paragraph starts.</summary>
    private static List<int> Starts(string text, string unit) => unit switch
    {
        "word" => AWord().Matches(text).Select(m => m.Index).ToList(),
        "sentence" => ASentence().Matches(text).Where(m => m.Value.Any(char.IsLetterOrDigit)).Select(m => m.Index).ToList(),
        // Where blank lines set paragraphs apart, single line breaks don't.
        "paragraph" when text.Trim().Contains("\n\n") => AParagraph().Matches(text).Select(m => m.Index).ToList(),
        _ => ALine().Matches(text).Select(m => m.Index).ToList(),
    };

    /// <summary>The last place these words stand before <paramref name="limit"/>, as said or as a close sound-alike.</summary>
    private static (int Start, int End)? Find(string text, string said, int limit)
    {
        var want = said.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var words = ALetterWord().Matches(text).Where(m => m.Index + m.Length <= limit).ToList();
        foreach (var close in new[] { false, true })
            for (var i = words.Count - want.Length; i >= 0; i--)
                if (Enumerable.Range(0, want.Length).All(k => Same(words[i + k].Value, want[k], close)))
                    return (words[i].Index, words[i + want.Length - 1].Index + words[i + want.Length - 1].Length);
        return null;
    }

    private static bool Same(string there, string said, bool close)
    {
        there = there.ToLowerInvariant().Replace('’', '\'');
        return there == said || close && said.Length >= 4 && SoundAlike.Score(said, there) >= 0.8;
    }

    private static string Named(string s) => NamedLead().Replace(s.Trim(), "").Trim();

    private static string UnitOf(string s) => s.StartsWith("para") ? "paragraph" : s.StartsWith("sent") ? "sentence" : s.StartsWith("line") ? "line" : "word";

    private static readonly string[] Numbers = ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
        "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty"];

    private static int? Number(string s) => s switch
    {
        "" => 1,
        "to" or "too" or "couple" or "couple of" => 2,
        "tree" or "few" => 3,
        "for" => 4,
        _ when int.TryParse(s, out var n) => n <= 200 ? n : null,
        _ => Array.IndexOf(Numbers, s) is >= 0 and var i ? i + 1 : null,
    };

    private const string Units = @"(?<u>words?|sentences?|lines?|paragraphs?|para)";
    private const string Said = @"(?: (?:that )?i (?:just )?(?:said|wrote|typed))?$";

    // "The lead" and "delayed" are what the engine often makes of "delete"; what follows has to fit exactly.
    [GeneratedRegex(@"^(?:(?:okay|ok|dilo|please|now|and|or|then|also) )*(?:deleted?|deletes|delayed|dilute|the lead|the leap|the lite|erase|remove|cut(?: out)?|scratch|drop|clear|take out|get rid of) ")]
    private static partial Regex Lead();
    [GeneratedRegex(@"(?: please| now| for me)+$")] private static partial Regex Polite();
    [GeneratedRegex(@"^(?:the |my |those |these )?(?:very )?(?:last|past|previous|final|lost) (?:(?<n>couple(?: of)?|\w+) )?" + Units + Said)] private static partial Regex LastUnits();
    [GeneratedRegex(@"^(?:the |this |that |my )?(?:whole |entire |full |current )?" + Units + Said)] private static partial Regex Whole();
    [GeneratedRegex(@"^(?:the |my )?(?:very )?first (?:(?<n>couple(?: of)?|\w+) )?" + Units + "$")] private static partial Regex FirstUnits();
    [GeneratedRegex(@"^(?:(?:everything|all|anything|the part|the text|the words|the bit|text|words)(?: that goes)? )?from (?<r>.+)$")] private static partial Regex From();
    [GeneratedRegex(@" (?:all the way to|up to|through to|to|until|till|through) ")] private static partial Regex Connector();
    [GeneratedRegex(@"^(?:everything|all|anything|all the words|the words) (?<w>after|before) (?<r>.+)$")] private static partial Regex Beside();
    [GeneratedRegex(@"^the (?:word|words|phrase) (?<r>.+)$")] private static partial Regex Word();
    [GeneratedRegex(@"^(?:the )?(?:word|words|phrase) (?=\w)")] private static partial Regex NamedLead();
    [GeneratedRegex(@"[^\p{L}\p{N}' ]+")] private static partial Regex NotWords();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"[^\s]*[\p{L}\p{N}][^\s]*")] private static partial Regex AWord();
    [GeneratedRegex(@"[\p{L}\p{N}]+(?:['’][\p{L}\p{N}]+)*")] private static partial Regex ALetterWord();
    [GeneratedRegex(@"[^\s](?:[^\n]*?[.!?…]+[""'”’)]*(?=\s|$)|[^\n]*)")] private static partial Regex ASentence();
    [GeneratedRegex(@"[^\n]*[^\s][^\n]*")] private static partial Regex ALine();
    [GeneratedRegex(@"[^\n]*[^\s](?:[^\n]|\n(?!\s*\n))*")] private static partial Regex AParagraph();
}
