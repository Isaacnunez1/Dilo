using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

public enum NavKind
{
    Click, DoubleClick, RightClick, ShowNumbers, ShowGrid, Hide, Number, Scroll, Go, Chat, Site, Search, Keys, Window, Find,
    Type, StartTyping, StopTyping, HandsFreeOn, HandsFreeOff, Sleep, Wake,
}

/// <summary>Getting around the PC by voice: what to do, to what, and how many times (or which number).</summary>
public sealed record Navigation(NavKind Kind, string Target = "", int Amount = 1)
{
    /// <summary>Said in the same breath: "go to the Dilo app chat and type hello".</summary>
    public string? ThenType { get; init; }
    public bool ThenEnter { get; init; }
    /// <summary>Said with "open", "launch" or "start": an app that isn't running may be started. "Go to the store" starts nothing.</summary>
    public bool Opens { get; init; }
    /// <summary>Said with a word that's also everyday talk ("hit", "pick", "open"), not "click": only acted on when it plainly names something.</summary>
    public bool Loose { get; init; }
    /// <summary>"Close Chrome", "minimize Word": the window meant, when it isn't the one in front.</summary>
    public string? Of { get; init; }
    /// <summary>"Open a NEW Chrome window": "window", "tab" or "chat"; null to go to the one that's there.</summary>
    public string? New { get; init; }
    /// <summary>For a scroll that keeps going until it's stopped: 1 slow, 2 steady, 3 fast. 0 is an ordinary scroll, done at once.</summary>
    public int Pace { get; init; }
    /// <summary>The keys to press together, for <see cref="NavKind.Keys"/>.</summary>
    public IReadOnlyList<ushort> Chord { get; init; } = [];
}

/// <summary>
/// Understands "click Send", "scroll down", "go to Chrome", "show numbers"… Only a whole phrase in one of these
/// forms counts. Whether the thing named is really there is checked later; if it isn't, the words are typed.
/// </summary>
public static partial class NavigationParser
{
    private const int MostTargetWords = 8;

    /// <param name="marksShown">Numbers are on the screen, so a bare "five" is one of them.</param>
    /// <remarks>For <see cref="NavKind.ShowNumbers"/>, Target is the kind to number ("link", "button"…, or all kinds) and Amount 0 means everything at once.</remarks>
    /// <param name="handsFree">Nothing is typed unless asked, so short forms ("copy", "close") are safe too.</param>
    /// <param name="switcher">The window switcher (Alt + Tab) is open, so "next", "back" and "select" move in it.</param>
    public static Navigation? Parse(string heard, bool marksShown = false, bool handsFree = false, bool switcher = false)
    {
        if (switcher && InSwitcher(Spaces().Replace(NotWords().Replace(heard.ToLowerInvariant().Replace('’', '\''), " "), " ").Trim()) is { } move) return move;
        // "Type" and what follows is kept as said.
        if (handsFree && TypeThis().Match(heard) is { Success: true } type)
            return Typed(new Navigation(NavKind.Type), type.Groups["t"].Value);
        if (ThenType().Match(heard) is { Success: true } both && Parse(heard[..both.Index], marksShown, handsFree) is { Kind: NavKind.Go or NavKind.Chat or NavKind.Click or NavKind.Number } first)
            return Typed(first, both.Groups["t"].Value);

        var t = Plain(heard);
        if (t.Length == 0) return null;

        if (marksShown)
        {
            var n = Mark().Match(t);
            if (n.Success && Numbers.Parse(n.Groups["n"].Value, homophones: true) is { } mark)
                return new Navigation(NavKind.Number, n.Groups["v"].Value switch { var v when v.StartsWith("double") => "double", var v when v.StartsWith("right") => "right", _ => "" }, mark);
        }
        if (HandsOn().IsMatch(t)) return new Navigation(NavKind.HandsFreeOn);
        if (HandsOff().IsMatch(t) || handsFree && t is "stop listening") return new Navigation(NavKind.HandsFreeOff);
        if (handsFree)
        {
            if (Sleep().IsMatch(t)) return new Navigation(NavKind.Sleep);
            if (Wake().IsMatch(t)) return new Navigation(NavKind.Wake);
            if (StartType().IsMatch(t)) return new Navigation(NavKind.StartTyping);
            if (StopType().IsMatch(t)) return new Navigation(NavKind.StopTyping);
        }
        if (ShowNumbers().Match(t) is { Success: true } show)
        {
            // "Show links" numbers only the links; "show all numbers" numbers everything at once, however much.
            var kind = show.Groups["k"].Value switch
            {
                var k when k.StartsWith("link") => "link", var k when k.StartsWith("button") => "button", var k when k.StartsWith("tab") => "tab",
                var k when k.StartsWith("menu") => "menu", var k when k.StartsWith("box") || k.StartsWith("field") || k.StartsWith("text") => "box",
                _ => "",
            };
            return new Navigation(NavKind.ShowNumbers, kind, show.Groups["all"].Success || show.Groups["k"].Value == "everything" || t == "number everything" ? 0 : 1);
        }
        if (ShowGrid().IsMatch(t)) return new Navigation(NavKind.ShowGrid);
        // "Open alt tab", "show windows": the switcher, which stays open for "next", "back" and "select".
        if (t is not ("windows" or "the windows") && Switcher().IsMatch(t)
            && !(t.StartsWith("press ") || t.StartsWith("hit ")) ) return new Navigation(NavKind.Window, "switcher");
        if (HideMarks().IsMatch(t) || marksShown && t is "cancel" or "never mind" or "hide") return new Navigation(NavKind.Hide);

        // "Keep scrolling down", "scroll down slowly": it goes on by itself until it's stopped.
        if (Glide().Match(t) is { Success: true } glide)
            return new Navigation(NavKind.Scroll, glide.Groups["d"].Success ? glide.Groups["d"].Value : "down")
            {
                Pace = glide.Groups["p"].Value is var p && p.StartsWith("slow") ? 1 : p.Length > 0 ? 3 : 2,
            };
        if (Scroll().Match(t) is { Success: true } s)
        {
            var amount = s.Groups["a"].Value;
            var times = s.Groups["n"].Success ? Math.Clamp(Numbers.Parse(s.Groups["n"].Value) ?? 1, 1, 10) : 0;
            return new Navigation(NavKind.Scroll, s.Groups["d"].Value,
                times > 0 ? 6 * times : amount.Contains("little") || amount.Contains("bit") ? 2 : amount.Contains("page") || amount.Contains("some more") ? 8 : amount.Length > 0 ? 15 : 6);
        }
        if (ScrollEnd().Match(t) is { Success: true } end) return new Navigation(NavKind.Scroll, end.Groups["d"].Value is "top" or "beginning" or "up" ? "top" : "bottom");

        // "Open up a new tab", "close the current tab", "switch to the next tab": the same as without the extra words.
        if ((Fixed(t, handsFree) ?? Fixed(Filler().Replace(t, " ").Trim(), handsFree)) is { } known) return known;
        if (WindowOf().Match(t) is { Success: true } of && !Long(of.Groups["t"].Value) && !of.Groups["t"].Value.EndsWith(" tab", StringComparison.Ordinal))
            return new Navigation(NavKind.Window, Op(of.Groups["o"].Value)) { Of = of.Groups["t"].Value.Trim() };
        if (NewChat().Match(t) is { Success: true } talk)
            return talk.Groups["t"].Success && !Long(talk.Groups["t"].Value)
                ? new Navigation(NavKind.Go, talk.Groups["t"].Value.Trim()) { New = "chat" }
                : new Navigation(NavKind.Click, "new chat");

        if (Press().Match(t) is { Success: true } press)
        {
            var times = press.Groups["n"].Success ? Numbers.Parse(press.Groups["n"].Value) ?? 1 : 1;
            if (ChordOf(press.Groups["k"].Value) is { Count: > 0 } chord)
                return new Navigation(NavKind.Keys, press.Groups["k"].Value, Math.Clamp(times, 1, 50)) { Chord = chord };
        }
        if (Tab().Match(t) is { Success: true } tab && Numbers.Parse(tab.Groups["n"].Value) is >= 1 and <= 8 and var which)
            return Keys($"tab {which}", 0x11, (ushort)('0' + which));

        if (SearchFor().Match(heard.Trim().TrimEnd('.', '!', ' ')) is { Success: true } search)
        {
            var explicitly = search.Groups["w"].Success;
            // "Search for a new supplier" could be words to type: the app then only searches when a browser is in front.
            return new Navigation(NavKind.Search, search.Groups["q"].Value.Trim(), explicitly || handsFree ? 1 : 0);
        }
        if (FindHere().Match(heard.Trim().TrimEnd('.', '!', ' ')) is { Success: true } find) return new Navigation(NavKind.Find, find.Groups["q"].Value.Trim());

        if (Click().Match(t) is { Success: true } click)
        {
            var kind = click.Groups["v"].Value switch
            {
                var v when v.StartsWith("double") => NavKind.DoubleClick,
                var v when v.StartsWith("right") => NavKind.RightClick,
                _ => NavKind.Click,
            };
            var target = click.Groups["t"].Value.Trim();
            if (target is "here" or "it" or "that" or "this") target = "";
            // A bare "click" clicks where the pointer is; "press" and "choose" need something to press.
            if (target.Length == 0 && !click.Groups["v"].Value.Contains("click") || Long(target)) return null;
            return new Navigation(kind, target) { Loose = !click.Groups["v"].Value.Contains("li") };
        }

        if (NewOf().Match(t) is { Success: true } fresh && !Long(fresh.Groups["t"].Value))
            return new Navigation(NavKind.Go, fresh.Groups["t"].Value.Trim()) { New = fresh.Groups["w"].Value };
        if (Go().Match(t) is { Success: true } go)
        {
            if (SiteIn(heard) is { } site) return new Navigation(NavKind.Site, site);
            var target = go.Groups["t"].Value.Trim();
            if (Long(target) || target is "it" or "that" or "this" or "there" or "here") return null;
            if (ChatName().Match(target) is { Success: true } chat) return new Navigation(NavKind.Chat, chat.Groups["c"].Value);
            return new Navigation(NavKind.Go, target) { Loose = true, Opens = OpenVerb().IsMatch(t) };
        }
        return null;
    }

    private static Navigation Typed(Navigation first, string text)
    {
        text = text.Trim();
        // "…and type hello, press enter"
        var words = Commands.BeforeEnter(text);
        text = (words ?? text).Trim();
        if (text.Length > 0) text = char.ToUpperInvariant(text[0]) + text[1..];
        return first.Kind == NavKind.Type ? first with { Target = text, ThenEnter = words is not null } : first with { ThenType = text, ThenEnter = words is not null };
    }

    private static Navigation Keys(string name, params ushort[] chord) => new(NavKind.Keys, name) { Chord = chord };

    private static Navigation? Fixed(string t, bool handsFree)
    {
        const ushort Ctrl = 0x11, Shift = 0x10, Alt = 0x12, Win = 0x5B, TabKey = 0x09;
        switch (t)
        {
            case "new tab" or "open a new tab" or "open new tab" or "open a tab": return Keys("new tab", Ctrl, 'T');
            case "close tab" or "close the tab" or "close this tab" or "close that tab": return Keys("close tab", Ctrl, 'W');
            case "reopen tab" or "reopen the tab" or "reopen that tab" or "reopen closed tab" or "reopen the last tab" or "reopen the closed tab" or "bring back the tab" or "bring the tab back": return Keys("reopen tab", Ctrl, Shift, 'T');
            case "next tab" or "go to the next tab" or "go to next tab" or "switch to the next tab" or "switch to next tab": return Keys("next tab", Ctrl, TabKey);
            case "previous tab" or "last tab" or "go to the previous tab" or "go to previous tab" or "switch to the previous tab" or "go back a tab": return Keys("previous tab", Ctrl, Shift, TabKey);
            case "new window" or "open a new window" or "open new window" or "open another window": return Keys("new window", Ctrl, 'N');
            case "new incognito window" or "open a new incognito window" or "open an incognito window" or "incognito window" or "new private window"
                or "open a new private window" or "open a private window" or "open incognito" or "go incognito": return Keys("private window", Ctrl, Shift, 'N');
            case "redo" or "redo that" or "redo it": return Keys("redo", Ctrl, 'Y');
            case "go back" or "go back a page" or "previous page" or "back a page": return Keys("back", Alt, 0x25);
            case "go forward" or "go forward a page" or "forward a page": return Keys("forward", Alt, 0x27);
            case "refresh" or "refresh the page" or "refresh this page" or "refresh page" or "reload" or "reload the page" or "reload page": return Keys("refresh", 0x74);
            case "address bar" or "go to the address bar" or "click the address bar" or "click address bar": return Keys("address bar", Ctrl, 'L');
            case "zoom in": return Keys("zoom in", Ctrl, 0xBB);
            case "zoom out": return Keys("zoom out", Ctrl, 0xBD);
            case "page down": return Keys("page down", 0x22);
            case "page up": return Keys("page up", 0x21);
            case "copy that" or "copy it" or "copy this": return Keys("copied", Ctrl, 'C');
            case "cut that" or "cut it" or "cut this": return Keys("cut", Ctrl, 'X');
            case "paste that" or "paste it" or "paste it here" or "paste here": return Keys("pasted", Ctrl, 'V');
            case "select all" or "select everything": return Keys("select all", Ctrl, 'A');
            case "save the file" or "save the document" or "save this file" or "save this document" or "save this" or "save it" or "save that": return Keys("save", Ctrl, 'S');
            case "open the start menu" or "open start" or "start menu" or "open start menu" or "click start": return Keys("Start", Win);
            case "show the desktop" or "show desktop" or "show me the desktop" or "go to the desktop" or "go to desktop" or "minimize everything" or "minimise everything": return Keys("desktop", Win, 'D');
            case "next window" or "switch window" or "switch windows" or "last window" or "previous window" or "go to the other window": return new Navigation(NavKind.Window, "next");
            case "task view" or "open task view" or "show task view": return Keys("windows", Win, TabKey);
            case "snap left" or "snap window left" or "move window left" or "move the window left" or "snap the window left": return Keys("left", Win, 0x25);
            case "snap right" or "snap window right" or "move window right" or "move the window right" or "snap the window right": return Keys("right", Win, 0x27);
        }
        if (handsFree)
            switch (t)
            {
                case "copy": return Keys("copied", Ctrl, 'C');
                case "cut": return Keys("cut", Ctrl, 'X');
                case "paste": return Keys("pasted", Ctrl, 'V');
                case "save": return Keys("save", Ctrl, 'S');
                case "back": return Keys("back", Alt, 0x25);
                case "forward": return Keys("forward", Alt, 0x27);
                case "escape": return Keys("escape", 0x1B);
                case "backspace": return Keys("backspace", 0x08);
            }
        if (WindowOp().Match(t) is { Success: true } w)
            return new Navigation(NavKind.Window, Op(w.Groups["o"].Value));
        return null;
    }

    private static string Op(string said) => said[..3] switch { "clo" or "exi" or "qui" => "close", "min" => "minimize", "max" or "ful" => "maximize", _ => "restore" };

    private static bool Long(string target) => target.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > MostTargetWords;

    /// <summary>"youtube.com" out of "Go to YouTube dot com."; null when no web address was said.</summary>
    private static string? SiteIn(string heard)
    {
        var t = Spaces().Replace(heard.ToLowerInvariant().Trim().TrimEnd('.', '!', '?', ' '), " ");
        t = Dot().Replace(t, ".");
        t = Slash().Replace(t, "/");
        return Address().Match(t) is { Success: true } m ? m.Groups["a"].Value.Replace(" ", "") : null;
    }

    /// <summary>The keys in "control shift t", "down arrow", "f5"; null when it isn't all keys.</summary>
    private static List<ushort>? ChordOf(string said)
    {
        var words = said.Replace("page down", "pagedown").Replace("page up", "pageup").Replace("print screen", "printscreen")
            .Replace("caps lock", "capslock").Replace("back space", "backspace").Replace("space bar", "space").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var keys = new List<ushort>();
        foreach (var w in words)
        {
            if (w is "the" or "key" or "arrow" or "and" or "button") continue;
            // "Control plus" is two keys; "control plus s" is Ctrl + S.
            if (w == "plus" && w != words[^1]) continue;
            ushort? k = w switch
            {
                "control" or "ctrl" => 0x11, "shift" => 0x10, "alt" or "alternate" => 0x12, "windows" or "win" => 0x5B,
                "escape" or "esc" => 0x1B, "tab" => 0x09, "enter" or "return" => 0x0D, "space" => 0x20, "backspace" => 0x08, "delete" => 0x2E,
                "up" => 0x26, "down" => 0x28, "left" => 0x25, "right" => 0x27, "home" => 0x24, "end" => 0x23,
                "pageup" => 0x21, "pagedown" => 0x22, "capslock" => 0x14, "printscreen" => 0x2C,
                "plus" => 0xBB, "minus" => 0xBD, "zero" => 0x30,
                _ when w.Length == 1 && char.IsAsciiLetterOrDigit(w[0]) => char.ToUpperInvariant(w[0]),
                _ when w[0] == 'f' && int.TryParse(w[1..], out var f) && f is >= 1 and <= 12 => (ushort)(0x6F + f),
                _ => null,
            };
            if (k is null) return null;
            if (!keys.Contains(k.Value)) keys.Add(k.Value);
        }
        // Several plain keys aren't one press ("press a b"), nor is a lone letter ("press a").
        var plain = keys.Count(k => k is not (0x11 or 0x10 or 0x12 or 0x5B));
        if (plain > 1 || keys.Count == 1 && char.IsAsciiLetterOrDigit((char)keys[0]) && keys[0] is >= 0x30 and <= 0x5A) return null;
        return keys;
    }

    /// <summary>What's said while the window switcher is open: which way to go, how far, and when to stop.</summary>
    private static Navigation? InSwitcher(string t)
    {
        var times = 1;
        if (SwitcherTimes().Match(t) is { Success: true } m && Numbers.Parse(m.Groups["n"].Value) is { } n and >= 1 and <= 20)
        {
            times = n;
            t = t[..m.Index].Trim();
        }
        t = SwitcherFiller().Replace(t, "").Trim();
        return t switch
        {
            "next" or "next one" or "next window" or "forward" or "forwards" or "right" or "tab" or "again" or "keep going" or "one more" or "the next" or "next next"
                => new Navigation(NavKind.Window, "switcher next", t == "next next" ? 2 : times),
            "back" or "backward" or "backwards" or "previous" or "previous one" or "previous window" or "left" or "last one" or "the one before" or "back one"
                => new Navigation(NavKind.Window, "switcher back", times),
            "down" => new Navigation(NavKind.Window, "switcher down", times),
            "up" => new Navigation(NavKind.Window, "switcher up", times),
            "select" or "select it" or "select that" or "select that one" or "select this one" or "that one" or "this one" or "that window" or "this window" or "open it" or "open that"
                or "open that one" or "choose that" or "choose that one" or "pick that" or "pick that one" or "enter" or "press enter" or "okay" or "ok" or "yes" or "there" or "stop" or "stop there"
                or "switch" or "switch to it" or "switch to that" or "go to it" or "go to that one" or "go there" or "choose" or "confirm" or "done"
                => new Navigation(NavKind.Window, "switcher select"),
            "cancel" or "close" or "close it" or "never mind" or "nevermind" or "escape" or "press escape" or "exit" or "hide" or "go away" or "close the menu" or "close alt tab"
                => new Navigation(NavKind.Window, "switcher cancel"),
            _ => null,
        };
    }

    [GeneratedRegex(@"\s+(?<n>\S+)\s+(?:times|more|windows|over)$|\s+(?<n>once|twice|two|three|four|five|six|seven|eight|nine|ten|\d+)$")] private static partial Regex SwitcherTimes();
    [GeneratedRegex(@"^(?:and |then |now |please )*(?:go |move |go to the |go to |one )?(?=\S)|(?<=\S) please$")] private static partial Regex SwitcherFiller();
    [GeneratedRegex(@"^(?:(?:open|show|bring up|pull up|give me|do|press|hit|use|start|launch)\s+)?(?:(?:me|up)\s+)?(?:(?:the|my|all|an|a|all my|all the)\s+)?(?:(?:open|running)\s+)?(?:(?:alt|all|old|out|ault)\s*tab(?:\s+(?:menu|switcher|screen|view|window|thing))?|windows(?:\s+(?:menu|switcher|list|picker))?|window\s+(?:menu|list|picker)|(?:window|app|task|application)\s+switcher|windows i have open|what's open|whats open|what is open)$")]
    private static partial Regex Switcher();

    private static string Plain(string s)
    {
        var t = NotWords().Replace(s.ToLowerInvariant().Replace('’', '\''), " ");
        t = Spaces().Replace(t, " ").Trim();
        t = Lead().Replace(t, "");
        return Tail().Replace(t, "").Trim();
    }

    [GeneratedRegex(@"[^\p{L}\p{N}' ]+")] private static partial Regex NotWords();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"^(?:(?:hey|okay|ok|dilo|now|please|then|and|can you|could you) )+")] private static partial Regex Lead();
    [GeneratedRegex(@"(?: please| for me| now)+$")] private static partial Regex Tail();
    [GeneratedRegex(@"^\W*(?:(?:okay|ok|dilo|now|then|and|please)[\s,.]+)*(?:type|dictate|write (?:down|this down|this))(?: the words?)?[\s,:.]+(?<t>\S.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex TypeThis();
    [GeneratedRegex(@"[\s,.;]+(?:and |and,? then |then )(?:type|write|say)[\s,:]+(?<t>\S.*)$|[.,;]\s*type[\s,:]+(?<t>\S.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex ThenType();
    [GeneratedRegex(@"^(?:(?<v>click|double click|right click|press|tap|open|number|choose|select|pick|go to)(?: on)? )?(?:number )?(?<n>[\w ]+)$")] private static partial Regex Mark();
    [GeneratedRegex(@"^(?:turn on |start |go |switch to |use )?(?:hands? ?free)(?: mode)?(?: on)?$|^start listening$|^keep listening$")] private static partial Regex HandsOn();
    [GeneratedRegex(@"^(?:turn off|stop|leave|exit|end|quit) (?:the )?hands? ?free(?: mode)?$|^hands? ?free(?: mode)? off$")] private static partial Regex HandsOff();
    [GeneratedRegex(@"^go to sleep$|^(?:take a )?nap$")] private static partial Regex Sleep();
    [GeneratedRegex(@"^wake up(?: dilo)?$")] private static partial Regex Wake();
    [GeneratedRegex(@"^(?:start|begin) (?:typing|dictating|dictation|writing)$|^(?:typing|dictation) mode$|^take (?:a note|dictation)$")] private static partial Regex StartType();
    [GeneratedRegex(@"^(?:stop|end|finish|done) (?:typing|dictating|dictation|writing)$|^command mode$|^commands? only$")] private static partial Regex StopType();
    [GeneratedRegex(@"^(?:show|display|give me|see|number)(?: me)?(?<all> all| every)?(?: of)?(?: the)? (?<k>numbers?|labels|buttons|links|boxes|fields|text boxes|tabs|menus|options|everything)(?: numbers?)?$|^what can i (?:click|say|press)(?: here| on)?$|^number everything$")] private static partial Regex ShowNumbers();
    [GeneratedRegex(@"^(?:show|display)(?: me)?(?: the| a)? (?:mouse )?grid$|^mouse grid$")] private static partial Regex ShowGrid();
    [GeneratedRegex(@"^(?:hide|remove|close|clear)(?: the| all(?: the)?)? (?:numbers?|labels|grid|areas?)$")] private static partial Regex HideMarks();
    [GeneratedRegex(@"^(?:scroll|squirrel|scrolled|scrawl|stroll|scroll it|scroll the page)(?: to the| back)? (?<d>down|up|left|right)(?<a> a (?:little|tiny)(?: bit)?(?: more)?| a bit(?: more)?| a lot(?: more)?| some more| more| further| way down| fast| a page| (?<n>\w+) (?:times|pages?)| twice)?$")] private static partial Regex Scroll();
    [GeneratedRegex(@"^(?:keep|start|begin|continue) (?:on )?(?:scrolling|squirreling|strolling)(?: (?<d>down|up))?(?: (?<p>slowly|slow|fast|faster|quickly))?$|^(?:auto ?scroll|automatic scroll(?:ing)?)(?: (?<d>down|up))?$|^(?:scroll|squirrel|stroll)(?: (?<d>down|up))? (?:(?<p>slowly|slow|quickly)|continuously|smoothly|non ?stop|(?:un)?til i say stop|and keep going|and don't stop|without stopping)$|^(?:keep going|keep moving|keep on going) (?<d>down|up)$", RegexOptions.ExplicitCapture)]
    private static partial Regex Glide();
    [GeneratedRegex(@"^(?:scroll|go)(?: all the way)?(?: up| down)? to the (?:very )?(?<d>top|bottom|beginning|end)(?: of the (?:page|document|window|list))?$|^scroll all the way (?<d>up|down)$")] private static partial Regex ScrollEnd();
    [GeneratedRegex(@"^(?:press|hit|push)(?: the)? (?<k>.+?)(?: (?<n>\w+) times| (?<n>twice))?$")] private static partial Regex Press();
    [GeneratedRegex(@"^(?:go to |switch to |open )?(?:the )?tab (?:number )?(?<n>\w+)$")] private static partial Regex Tab();
    [GeneratedRegex(@"^\W*(?:(?:okay|ok|dilo|please|now)[\s,]+)*(?:(?<w>google)(?!'s)(?! (?:is|was|has|had|will|says|said|announced|docs|drive|maps|calendar|sheets|chrome|meet|and|or)\b)|(?<w>search (?:the web|google|online|the internet) for)|search(?: for)?|look up)\s+(?<q>\S.*)$", RegexOptions.IgnoreCase)] private static partial Regex SearchFor();
    [GeneratedRegex(@"^\W*(?:(?:okay|ok|dilo|please|now)[\s,]+)*find\s+(?!out\b)(?:the words? )?(?<q>\S.*?) (?:on|in) (?:this|the) (?:page|document|window)$", RegexOptions.IgnoreCase)] private static partial Regex FindHere();
    [GeneratedRegex(@"^(?<v>double click|right click|left click|click|clique|clic|klick|clicked|press|push|hit|tap|choose|select|pick)(?: on)?(?: (?:the|my))?(?<t>(?: .+)?)$")] private static partial Regex Click();
    [GeneratedRegex(@"^(?:go(?: over| back)? (?:to|on to|onto|on|into|in)|switch (?:over |back )?to|open(?: up)?|launch|bring up|pull up|take me to|get me to|bring me to|jump to|head (?:over )?to|navigate to|focus(?: on)?|visit)(?: (?:the|my|a|an))? (?<t>.+)$")] private static partial Regex Go();
    // "Open a new Claude window", "new Chrome tab", "open Chrome in a new window", "open a new window in Chrome".
    [GeneratedRegex(@"^(?:(?:open|start|launch|make|create|give me|get me|bring up|i want|i need)(?: up)? )?(?:a |an |another |one more )?(?:new |another |fresh )(?:(?<t>.+?) (?<w>window|tab)|(?<w>window|tab) (?:in|of|for|on|with|to) (?:the |my )?(?<t>.+))$|^(?:open|start|launch|bring up)(?: up)? (?:the |my )?(?<t>.+?) (?:in|on) (?:a |another )?(?:new |another |separate )(?<w>window|tab)$")] private static partial Regex NewOf();
    [GeneratedRegex(@"^(?:open|launch|start|pull up|bring up)\b")] private static partial Regex OpenVerb();
    [GeneratedRegex(@"(?<=^(?:open|switch|go|close|reopen)) up | the current | current | the active ")] private static partial Regex Filler();
    [GeneratedRegex(@"^(?:(?:chat|conversation|channel|thread|dm) (?:with|called|named|for|about) (?:the )?(?<c>.+)|(?<c>.+?)(?:'s)? (?:chat|conversation|channel|thread|dms?))$")] private static partial Regex ChatName();
    [GeneratedRegex(@"^(?<o>close|exit|quit|minimi[sz]e|maximi[sz]e|restore|full ?screen)(?: (?:the|this|that|my))?(?: (?:window|app|program|application|screen))$|^(?<o>minimi[sz]e|maximi[sz]e)(?: (?:it|this|that))?$|^(?<o>close|exit|quit) (?:it|this|that)$|^(?:make (?:this|it|that|the window) |go )(?<o>full ?screen)$")] private static partial Regex WindowOp();
    // "Close Chrome", "minimize the Word window".
    [GeneratedRegex(@"^(?<o>close|quit|exit|minimi[sz]e|maximi[sz]e) (?:the |my )?(?<t>.+?)(?: window| app)?$")] private static partial Regex WindowOf();
    [GeneratedRegex(@"^(?:(?:start|open|begin|create|make)(?: up)? )?(?:a |another )?new (?:chat|conversation|thread)(?: (?:in|with|on|for) (?:the |my )?(?<t>.+))?$")] private static partial Regex NewChat();
    [GeneratedRegex(@"\s+dot\s+|\s*\.\s*(?=[a-z])")] private static partial Regex Dot();
    [GeneratedRegex(@"\s+slash\s+")] private static partial Regex Slash();
    [GeneratedRegex(@"(?<=^|\s)(?:https?://)?(?<a>(?:[a-z0-9-]+\.)+(?:com|org|net|io|ai|app|dev|co|gov|edu|us|uk|es|mx|me|tv|info|biz|shop|store|xyz|ca|de|fr|gg|ly|so|to)(?:/[a-z0-9\-._/]*)?)$")] private static partial Regex Address();
}

/// <summary>Numbers as people say them: "7", "seven", "twenty three", "one hundred and twelve".</summary>
public static class Numbers
{
    private static readonly string[] Small = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
        "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] Tens = ["twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    /// <param name="homophones">Only a number is expected, so "to" is two and "for" is four.</param>
    public static int? Parse(string said, bool homophones = false)
    {
        var words = said.ToLowerInvariant().Replace('-', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is 0 or > 6) return null;
        int total = 0, last = 0;
        var any = false;
        foreach (var raw in words)
        {
            var w = !homophones ? raw : raw switch { "to" or "too" => "two", "for" or "fore" => "four", "won" => "one", "tree" or "free" => "three", "ate" => "eight", "sex" or "sicks" => "six", "tin" => "ten", _ => raw };
            int value;
            if (w == "and" && any) continue;
            if (w == "twice" && words.Length == 1) return 2;
            if (w == "hundred") { if (total > 9) return null; total = Math.Max(1, total) * 100; last = 100; any = true; continue; }
            if (int.TryParse(w, out var digits)) value = digits;
            else if (Array.IndexOf(Small, w) is >= 0 and var s) value = s;
            else if (Array.IndexOf(Tens, w) is >= 0 and var t) value = (t + 2) * 10;
            else return null;
            // "Twenty three" and "hundred twelve" add up; "five six" isn't a number.
            if (any && !(last is >= 20 and < 100 && last % 10 == 0 && value is > 0 and < 10 || last == 100 && value < 100)) return null;
            total += value;
            last = value;
            any = true;
        }
        return any && total is >= 0 and < 1000 ? total : null;
    }
}
