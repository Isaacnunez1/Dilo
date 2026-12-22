using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>
/// "More", "again", "keep going", "the other way": said right after a command, they mean that command once more.
/// Only things that are safe to do twice are repeated: scrolling, pressing keys, clicking. Nothing that sends,
/// deletes or opens.
/// </summary>
public static partial class Repeats
{
    /// <summary>The command to run for what was said, given the one before; null when it isn't a "more".</summary>
    public static VoiceCommand? Parse(string heard, VoiceCommand? last)
    {
        if (last is not { Kind: CommandKind.Navigate, Go: { } go } || heard.Length > 60) return null;
        if (go.Kind is not (NavKind.Scroll or NavKind.Keys or NavKind.Click)) return null;
        var t = Spaces().Replace(NotWords().Replace(heard.ToLowerInvariant().Replace('’', '\''), " "), " ").Trim();
        t = Polite().Replace(t, "").Trim();
        if (t.Length == 0) return null;
        var scroll = go.Kind == NavKind.Scroll && go.Target is "up" or "down" or "left" or "right";

        // A scroll that's going by itself: "stop", "faster", "slower".
        if (scroll && go.Pace > 0)
        {
            if (Stop().IsMatch(t)) return Again(last, new Navigation(NavKind.Scroll, "stop"));
            if (Faster().IsMatch(t)) return Again(last, go with { Pace = Math.Min(3, go.Pace + 1) });
            if (Slower().IsMatch(t)) return Again(last, go with { Pace = Math.Max(1, go.Pace - 1) });
        }
        // "Keep going" after a scroll: it goes on by itself, so it needn't be said over and over.
        if (scroll && Keep().Match(t) is { Success: true } keep)
            return Again(last, go with { Pace = go.Pace > 0 ? go.Pace : 2, Target = keep.Groups["d"].Success ? keep.Groups["d"].Value : go.Target });

        if (Other().IsMatch(t))
            return scroll ? Again(last, go with { Target = Opposite(go.Target) }) : null;
        // "Back up", or just "up" and "down" (even "down, down, down") right after a scroll: the same step, that way.
        if (scroll && Way().Match(t) is { Success: true } way)
            return Again(last, go with { Target = way.Groups["d"].Value, Amount = Math.Clamp(go.Amount * t.Split(' ').Count(w => w == way.Groups["d"].Value), 1, 120) });
        // "More, more, more."
        if (Mores().IsMatch(t)) t = (t.Split(' ').Length) + " more times";

        var m = More().Match(t);
        if (!m.Success) return null;
        var times = m.Groups["n"].Success ? Count(m.Groups["n"].Value) : 1;
        if (times is null) return null;
        var direction = m.Groups["d"].Success ? m.Groups["d"].Value : m.Groups["d2"].Success ? m.Groups["d2"].Value : null;
        // "Down more" only means something after a scroll.
        if (direction is not null && !scroll) return null;
        var amount = go.Amount;
        if (go.Kind == NavKind.Scroll)
        {
            if (m.Groups["little"].Success) amount = Math.Max(2, amount / 2);
            else if (m.Groups["lot"].Success) amount *= 3;
            amount = Math.Clamp(amount * times.Value, 1, 120);
        }
        else if (go.Kind == NavKind.Keys) amount = Math.Clamp(Math.Max(1, amount) * times.Value, 1, 50);
        return Again(last, go with { Amount = amount, Target = direction ?? go.Target });
    }

    private static VoiceCommand Again(VoiceCommand last, Navigation go) => last with { Go = go with { ThenType = null, ThenEnter = false } };

    private static string Opposite(string d) => d switch { "up" => "down", "down" => "up", "left" => "right", _ => "left" };

    private static int? Count(string n) => n switch
    {
        "once" => 1, "twice" => 2, "thrice" => 3,
        _ => Numbers.Parse(n, homophones: true) is { } v and >= 1 and <= 20 ? v : null,
    };

    [GeneratedRegex(@"[^\p{L}\p{N}' ]")] private static partial Regex NotWords();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"^(?:(?:and|okay|ok|now|yeah|yes|please|uh|um|just|then|so|no|alright)\s+)+(?=\S)|\s+(?:please|thanks|thank you|for me|now)$")] private static partial Regex Polite();

    // "more", "a bit more", "again", "keep going", "do that again", "two more times", "down more", "more up", "further down"…
    [GeneratedRegex(@"^(?:(?<d>up|down|left|right) )?(?:(?:scroll |go |do it |do that |do the same |do the same thing |that |same |same thing |once |one |and )?(?:(?<little>(?:just )?a (?:little|tiny|wee)(?: bit)? (?:more|further)|(?:just )?a (?:bit|touch|tad) (?:more|further)|little more|little bit more|bit more|slightly more|a touch more)|(?<lot>a lot more|much more|way more|lots more|a lot further|much further|way further)|more|more more|some more|even more|more of that|more of the same|again|again again|more time|further|farther|keep going|keep scrolling|keep on going|go on|continue|repeat|repeat that|repeat it|one more time|once more|once again|same again|same thing again|do it again|do that again|do it once more|another|another one|one more|and another|encore)|do the same(?: thing)?|same thing|(?<n>once|twice|thrice|\S+) more(?: times?)?|(?:again|more) (?<n>once|twice|thrice|\S+)(?: times?)?|(?<n>\S+) more times|do (?:that|it) (?<n>\S+) more times|do (?:that|it) (?<n>twice|thrice)(?: more)?)(?: (?<d2>up|down|left|right))?(?: (?<n>twice|thrice|\S+ times))?$", RegexOptions.ExplicitCapture)]
    private static partial Regex More();
    [GeneratedRegex(@"^more(?: more){2,9}$")] private static partial Regex Mores();

    [GeneratedRegex(@"^(?:okay |ok |alright |and |now |you can )?(?:stop|stop it|stop scrolling|stop moving|stop there|stop here|stop right there|stop right here|that's enough|thats enough|enough|that's far enough|far enough|hold it|hold on|hold up|wait|pause|right there|right here|there|here|that's good|that's fine|that's it|that'll do|this is good|this is fine|freeze|halt|whoa|stop stop|okay|ok|good|perfect|great|done|no more|quit scrolling|cut it out|end scrolling|stay|stay there|stay here)$")]
    private static partial Regex Stop();
    [GeneratedRegex(@"^(?:go |scroll |move |can you go |make it )?(?:a (?:bit|little|lot|little bit) |much |way |even )?(?:faster|quicker|more quickly|speed up|speed it up|hurry up|hurry|too slow|pick up the pace|more speed)$")] private static partial Regex Faster();
    [GeneratedRegex(@"^(?:go |scroll |move |can you go |make it )?(?:a (?:bit|little|lot|little bit) |much |way |even )?(?:slower|more slowly|slow down|slow it down|slow|too fast|not so fast|easy|take it easy|less speed)$")] private static partial Regex Slower();
    [GeneratedRegex(@"^(?:keep going|keep scrolling|keep on going|keep on scrolling|keep moving|keep on|go on|continue|continue scrolling|carry on|don't stop|keep it going|keep it up|keep at it|resume|start again|go again|and on)(?: (?<d>up|down|left|right))?$", RegexOptions.ExplicitCapture)]
    private static partial Regex Keep();

    [GeneratedRegex(@"^(?:no )?(?:(?:go |scroll |back |go back )?(?:the )?(?:other|opposite) (?:way|direction)|reverse|reverse it|reverse direction|turn around|wrong way|not that way|too far|too much|way too far|not (?:that|so) (?:far|much)|go back a (?:bit|little)|back a (?:bit|little))$")]
    private static partial Regex Other();
    [GeneratedRegex(@"^(?:no )?(?:go |scroll |come )?back (?<d>up|down)$|^(?<d>up|down)(?: \k<d>){0,5}$", RegexOptions.ExplicitCapture)] private static partial Regex Way();
}
