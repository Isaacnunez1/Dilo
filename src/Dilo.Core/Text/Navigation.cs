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
    /// <param name="handsFree">Nothing is typed unless asked, so short forms ("copy", "back") and looser words ("can you shut this window") count too.</param>
    /// <param name="switcher">The window switcher (Alt + Tab) is open, so "next", "back" and "select" move in it.</param>
    public static Navigation? Parse(string heard, bool marksShown = false, bool handsFree = false, bool switcher = false)
    {
        var words = Words(heard);
        if (switcher && InSwitcher(words) is { } move) return move;
        // "Next in the switcher": a step said in the same breath as "open alt tab" (CommandSteps writes it this way).
        if (handsFree && words.EndsWith(InTheSwitcher, StringComparison.Ordinal) && InSwitcher(words[..^InTheSwitcher.Length]) is { } then) return then;
        // As it was said, for the commands whose own words look like a lead-in ("let me type", "I want to dictate").
        var whole = Plain(heard, handsFree);
        if (handsFree) heard = Phrasing.Bare(heard);
        // "Type" and what follows is kept as said.
        if (handsFree && TypeThis().Match(heard) is { Success: true } type)
            return Typed(new Navigation(NavKind.Type), type.Groups["t"].Value);
        if (ThenType().Match(heard) is { Success: true } both && Parse(heard[..both.Index], marksShown, handsFree) is { Kind: NavKind.Go or NavKind.Chat or NavKind.Click or NavKind.Number } first)
            return Typed(first, both.Groups["t"].Value);

        var t = Plain(heard, handsFree);
        if (t.Length == 0) return null;

        if (marksShown)
        {
            var n = Mark().Match(t);
            if (n.Success && Numbers.Parse(n.Groups["n"].Value, homophones: true) is { } mark)
                return new Navigation(NavKind.Number, n.Groups["v"].Value switch { var v when v.StartsWith("double") => "double", var v when v.StartsWith("right") => "right", _ => "" }, mark);
        }
        if ((Mode(t, handsFree) ?? (whole != t ? Mode(whole, handsFree) : null)) is { } mode) return new Navigation(mode);
        if (ShowNumbers().Match(t) is { Success: true } show || handsFree && (show = BareNumbers().Match(t)).Success)
        {
            // "Show links" numbers only the links; "show all numbers" numbers everything at once, however much.
            var kind = show.Groups["k"].Value switch
            {
                var k when k.StartsWith("link") => "link", var k when k.StartsWith("button") => "button", var k when k.StartsWith("tab") => "tab",
                var k when k.StartsWith("menu") => "menu", var k when k.StartsWith("box") || k.StartsWith("field") || k.StartsWith("text") => "box",
                _ => "",
            };
            var everything = show.Groups["all"].Success || show.Groups["k"].Value == "everything" || show.Groups["e"].Success;
            return new Navigation(NavKind.ShowNumbers, kind, everything ? 0 : 1);
        }
        if (ShowGrid().IsMatch(t) || handsFree && t is "grid" or "the grid") return new Navigation(NavKind.ShowGrid);
        // "Open alt tab", "show windows": the switcher, which stays open for "next", "back" and "select".
        // "Press alt tab" is the key itself, pressed once.
        if (!(t.StartsWith("press ") || t.StartsWith("hit ")) && (Switcher().IsMatch(t) || SwitcherAsked().IsMatch(t))) return new Navigation(NavKind.Window, "switcher");
        if (HideMarks().IsMatch(t) || marksShown && Dismiss().IsMatch(t)) return new Navigation(NavKind.Hide);

        if (handsFree && Monitor(t) is { } screen) return screen;
        if (Scrolled(t, handsFree) is { } scroll) return scroll;

        // "Open up a new tab", "close the current tab", "switch to the next tab": the same as without the extra words.
        if ((Fixed(t, handsFree) ?? Fixed(Filler().Replace(t, " ").Trim(), handsFree)) is { } known) return known;
        // "Close Chrome", "minimize Word"; with the command key also "shut Chrome", "close out of Word", "hide Slack".
        var of = handsFree ? WindowOfMore().Match(t) : Match.Empty;
        if (of.Success || (of = WindowOf().Match(t)).Success)
        {
            var named = of.Groups["t"].Value.Trim();
            if (!Long(named) && !named.EndsWith(" tab", StringComparison.Ordinal) && named is not ("up" or "it up" or "down" or "it" or "this" or "that" or "them" or "me" or "you" or "everything"))
                return new Navigation(NavKind.Window, Op(of.Groups["o"].Value)) { Of = named };
        }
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
        // "Control C", "down arrow twice": the keys alone, when they can't be anything else.
        if (handsFree && BareKeys().Match(t) is { Success: true } bare && ChordOf(bare.Groups["k"].Value) is { Count: > 0 } keys
            && (keys.Count > 1 && keys.Any(Modifier) || NamedKey().IsMatch(bare.Groups["k"].Value)))
            return new Navigation(NavKind.Keys, bare.Groups["k"].Value, Math.Clamp(bare.Groups["n"].Success ? Numbers.Parse(bare.Groups["n"].Value) ?? 1 : 1, 1, 50)) { Chord = keys };
        if (Tab().Match(t) is { Success: true } tab
            && (tab.Groups["o"].Success ? Array.IndexOf(Ordinals, tab.Groups["o"].Value) % 8 + 1 : Numbers.Parse(tab.Groups["n"].Value)) is >= 1 and <= 8 and var which)
            return Keys($"tab {which}", 0x11, (ushort)('0' + which));

        var said = heard.Trim().TrimEnd('.', '!', ' ');
        if (FindHere().Match(said.TrimEnd('?', ' ')) is { Success: true } find) return new Navigation(NavKind.Find, find.Groups["q"].Value.Trim());
        if (Searched(said, handsFree) is { } search) return search;

        if (ContextMenu().Match(t) is { Success: true } menu && !Long(menu.Groups["t"].Value)) return new Navigation(NavKind.RightClick, menu.Groups["t"].Value.Trim());
        if (Click().Match(t) is { Success: true } click || handsFree && (click = ClickMore().Match(t)).Success)
        {
            var verb = click.Groups["v"].Value;
            var kind = verb.StartsWith("double") ? NavKind.DoubleClick : verb.StartsWith("right") ? NavKind.RightClick : NavKind.Click;
            var target = click.Groups["t"].Value.Trim();
            // "Click twice" is a double click; "click once" is a click.
            if (ClickCount().Match(target) is { Success: true } count)
            {
                target = target[..count.Index].Trim();
                if (count.Groups["two"].Success && kind == NavKind.Click) kind = NavKind.DoubleClick;
            }
            if (target is "here" or "it" or "that" or "this" or "there" or "right here" or "right there" or "mouse" or "button" or "mouse button") target = "";
            // A bare "click" clicks where the pointer is; "press" and "choose" need something to press.
            if (target.Length == 0 && !verb.Contains("click") || Long(target)) return null;
            return new Navigation(kind, target) { Loose = !verb.Contains("li") };
        }

        if (NewOf().Match(t) is { Success: true } fresh && !Long(fresh.Groups["t"].Value))
            return new Navigation(NavKind.Go, fresh.Groups["t"].Value.Trim()) { New = fresh.Groups["w"].Value };
        if (Go().Match(t) is { Success: true } go || handsFree && ((go = GoMore().Match(t)).Success || (go = BringUp().Match(t)).Success))
        {
            if (SiteIn(heard) is { } site) return new Navigation(NavKind.Site, site);
            var target = go.Groups["t"].Value.Trim();
            // "Open alt tab and go next" is two steps (CommandSteps splits them), never an app of that name.
            if (Long(target) || target is "it" or "that" or "this" or "there" or "here" or "them" or "one" || AltTabFirst().IsMatch(target)) return null;
            if (ChatName().Match(target) is { Success: true } chat) return new Navigation(NavKind.Chat, chat.Groups["c"].Value);
            return new Navigation(NavKind.Go, target) { Loose = true, Opens = OpenVerb().IsMatch(t) };
        }
        // "Find the QoreBit chat": in a chat app, that's going to it.
        if (handsFree && FindChat().Match(t) is { Success: true } look && ChatName().Match(look.Groups["t"].Value) is { Success: true } found && !Long(found.Groups["c"].Value))
            return new Navigation(NavKind.Chat, found.Groups["c"].Value);
        return null;
    }

    /// <summary>Hands-free on and off, sleep and wake, typing mode: what changes how Dilo listens.</summary>
    private static NavKind? Mode(string t, bool handsFree)
    {
        if (HandsOn().IsMatch(t)) return NavKind.HandsFreeOn;
        if (HandsOff().IsMatch(t) || handsFree && StopListening().IsMatch(t)) return NavKind.HandsFreeOff;
        if (!handsFree) return null;
        if (Sleep().IsMatch(t)) return NavKind.Sleep;
        if (Wake().IsMatch(t)) return NavKind.Wake;
        if (StartType().IsMatch(t)) return NavKind.StartTyping;
        if (StopType().IsMatch(t)) return NavKind.StopTyping;
        return null;
    }

    /// <summary>Scrolling in all its forms: a step, a step of a given size, to the top or bottom, or on and on until stopped.</summary>
    private static Navigation? Scrolled(string t, bool handsFree)
    {
        // "Keep scrolling down", "scroll down slowly": it goes on by itself until it's stopped.
        if (Glide().Match(t) is { Success: true } glide)
            return new Navigation(NavKind.Scroll, glide.Groups["d"].Success ? glide.Groups["d"].Value : "down")
            {
                Pace = glide.Groups["p"].Value is var p && (p.StartsWith("slow") || p.StartsWith("gen") || p.StartsWith("grad")) ? 1 : p.Length > 0 ? 3 : 2,
            };
        if (ScrollEnd().Match(t) is { Success: true } end || handsFree && (end = ScrollEndMore().Match(t)).Success)
            return new Navigation(NavKind.Scroll, end.Groups["d"].Value is "top" or "beginning" or "start" or "up" ? "top" : "bottom");
        var s = Scroll().Match(t);
        // With the command key "go down a bit" and "further down" are scrolling too. A bare "down" is not: it's said all day.
        if (!s.Success && handsFree) s = GoScroll().Match(t);
        if (!s.Success && handsFree && (s = BareScroll().Match(t)).Success && s.Groups["pre"].Length + s.Groups["a"].Length == 0) return null;
        if (!s.Success) return null;
        var amount = s.Groups["pre"].Value + s.Groups["a"].Value;
        var times = s.Groups["n"].Success ? Math.Clamp(Numbers.Parse(s.Groups["n"].Value) ?? 1, 1, 10) : 0;
        var way = s.Groups["d"].Value switch { "lower" or "downward" or "downwards" => "down", "higher" or "upward" or "upwards" => "up", var d => d };
        return new Navigation(NavKind.Scroll, way,
            times > 0 ? 6 * times
            : amount.Contains("half") ? 4
            : amount.Contains("little") || amount.Contains("bit") || amount.Contains("slightly") || amount.Contains("touch") || amount.Contains("tad") || amount.Contains("smidge") ? 2
            : amount.Contains("twice") || amount.Contains("couple") ? 12
            : amount.Contains("few") ? 18
            : amount.Contains("once") || amount.Trim() is "again" or "back" or "on" or "back on" ? 6
            : amount.Contains("page") || amount.Contains("some") ? 8
            : amount.Trim().Length > 0 ? 15 : 6);
    }

    /// <summary>
    /// "Search up on Google. What week of the year is it?": a web search for "what week of the year is it". Only what's
    /// looked for goes in the search, never the words that ask for it.
    /// </summary>
    private static Navigation? Searched(string said, bool handsFree)
    {
        said = said.TrimEnd('?', '.', '!', ' ');
        var search = SearchFor().Match(said);
        if (!search.Success && handsFree) search = SearchMore().Match(said);
        if (!search.Success) return null;
        var query = AskedNicely().Replace(search.Groups["q"].Value.Trim(), "");
        var online = Online().Match(query);
        if (online.Success) query = query[..online.Index].Trim();
        query = query.Trim(' ', ',', '.', ':', ';', '"', '“', '”');
        var explicitly = search.Groups["w"].Success || online.Success;
        if (query.Length == 0 || query.ToLowerInvariant() is "it" or "that" or "this" or "them" or "something" or "things") return null;
        // "Look up at the sky", "look up from your phone": looking, not looking something up.
        if (search.Groups["look"].Success && LookingUp().IsMatch(query)) return null;
        // "Search for the truth is never easy": a sentence that starts that way.
        if (!handsFree && !explicitly && Sentence().IsMatch(query)) return null;
        // A pause after "Google" comes out as a full stop and a capital: "Search Google. What week…" asks for "what week…".
        if (query.Length > 1 && char.IsUpper(query[0]) && char.IsLower(query[1])
            && (search.Groups["gap"].Value.AsSpan().IndexOfAny('.', '!', '?') >= 0 || EverydayWord().IsMatch(query)))
            query = char.ToLowerInvariant(query[0]) + query[1..];
        // "Search for a new supplier" could be words to type: the app then only searches when a browser is in front.
        return new Navigation(NavKind.Search, query, explicitly || handsFree ? 1 : 0);
    }

    /// <summary>
    /// "Move this to the other monitor", "put Chrome on the second screen", "swap screens": the window goes to that
    /// screen. The target is "monitor other", "monitor left", "monitor main" or "monitor 2".
    /// </summary>
    private static Navigation? Monitor(string t)
    {
        if (SwapScreens().IsMatch(t)) return new Navigation(NavKind.Window, "monitor other");
        var m = ToScreen().Match(t);
        if (!m.Success) return null;
        string? where;
        if (m.Groups["n"].Success)
            where = m.Groups["n"].Value is "to" or "too" ? "2" : Numbers.Parse(m.Groups["n"].Value) is >= 1 and <= 9 and var n ? n.ToString() : null;
        else
            where = m.Groups["w"].Value switch
            {
                "other" or "next" or "another" or "opposite" or "different" => "other",
                "left" or "right" => m.Groups["w"].Value,
                "top" or "upper" or "above" => "up",
                "bottom" or "lower" or "below" => "down",
                "main" or "primary" or "big" or "bigger" or "biggest" or "large" or "larger" or "laptop" or "built in" => "main",
                var nth => Array.IndexOf(ScreenOrdinals, nth) is >= 0 and var i ? (i % 9 + 1).ToString() : null,
            };
        if (where is null) return null;
        // "Go to Chrome on the second monitor", "switch over to Excel on the left screen": going somewhere, not moving
        // the window in front. (That's "go to": the place it names decides what happens on that screen.)
        if (Regex.IsMatch(m.Groups["o"].Value.Trim(), @"^(?:(?:over|back) )?to \S")) return null;
        // "It", "this window": the one in front. Anything else names a window.
        var named = TheFront().Replace(m.Groups["o"].Value.Trim(), "").Trim();
        if (named is "me" or "us" or "up" or "you" || Long(named)) return null;
        named = WindowWord().Replace(named, "").Trim();
        return new Navigation(NavKind.Window, "monitor " + where) { Of = named.Length > 0 ? named : null };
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

    /// <summary>The commands that are one key press: tabs, back and forward, copy and paste, the window's place on the screen.</summary>
    private static Navigation? Fixed(string t, bool handsFree)
    {
        const ushort Ctrl = 0x11, Shift = 0x10, Alt = 0x12, Win = 0x5B, TabKey = 0x09;
        if (NewTab().IsMatch(t)) return Keys("new tab", Ctrl, 'T');
        if (ReopenTab().IsMatch(t)) return Keys("reopen tab", Ctrl, Shift, 'T');
        if (CloseTab().IsMatch(t)) return Keys("close tab", Ctrl, 'W');
        if (NextTab().IsMatch(t)) return Keys("next tab", Ctrl, TabKey);
        if (PreviousTab().IsMatch(t)) return Keys("previous tab", Ctrl, Shift, TabKey);
        if (PrivateWindow().IsMatch(t)) return Keys("private window", Ctrl, Shift, 'N');
        if (NewWindow().IsMatch(t)) return Keys("new window", Ctrl, 'N');
        if (Redo().IsMatch(t)) return Keys("redo", Ctrl, 'Y');
        if (GoBack().IsMatch(t) || handsFree && t is "back" or "backward" or "backwards") return Keys("back", Alt, 0x25);
        if (GoForward().IsMatch(t) || handsFree && t is "forward" or "forwards") return Keys("forward", Alt, 0x27);
        if (Refresh().IsMatch(t)) return Keys("refresh", 0x74);
        if (AddressBar().IsMatch(t)) return Keys("address bar", Ctrl, 'L');
        if (ZoomReset().IsMatch(t)) return Keys("reset zoom", Ctrl, 0x30);
        if (Zoom().Match(t) is { Success: true } zoom) return zoom.Groups["d"].Value == "out" ? Keys("zoom out", Ctrl, 0xBD) : Keys("zoom in", Ctrl, 0xBB);
        if (PageKey().Match(t) is { Success: true } page) return page.Groups["d"].Value == "down" ? Keys("page down", 0x22) : Keys("page up", 0x21);
        if (Copy().IsMatch(t) && (handsFree || t != "copy")) return Keys("copied", Ctrl, 'C');
        if (Cut().IsMatch(t) && (handsFree || t != "cut")) return Keys("cut", Ctrl, 'X');
        if (Paste().IsMatch(t) && (handsFree || t != "paste")) return Keys("pasted", Ctrl, 'V');
        if (SelectAll().IsMatch(t)) return Keys("select all", Ctrl, 'A');
        if (Save().IsMatch(t) && (handsFree || t != "save")) return Keys("save", Ctrl, 'S');
        if (StartMenu().IsMatch(t)) return Keys("Start", Win);
        if (Desktop().IsMatch(t)) return Keys("desktop", Win, 'D');
        if (OtherWindow().IsMatch(t) || handsFree && t is "switch back" or "flip back" or "other window") return new Navigation(NavKind.Window, "next");
        if (TaskView().IsMatch(t)) return Keys("windows", Win, TabKey);
        if (Snap().Match(t) is { Success: true } snap || (snap = SnapIt().Match(t)).Success)
            return snap.Groups["d"].Value == "left" ? Keys("left", Win, 0x25) : Keys("right", Win, 0x27);
        if (PreviousField().IsMatch(t)) return Keys("shift tab", Shift, TabKey);
        if (handsFree)
            switch (t)
            {
                case "escape" or "cancel": return Keys("escape", 0x1B);
                case "backspace": return Keys("backspace", 0x08);
            }
        if (Restored().IsMatch(t)) return new Navigation(NavKind.Window, "restore");
        if (Closed().IsMatch(t)) return new Navigation(NavKind.Window, "close");
        if (Minimized().IsMatch(t) || handsFree && Hidden().IsMatch(t)) return new Navigation(NavKind.Window, "minimize");
        if (Maximized().IsMatch(t) || handsFree && MaximizedMore().IsMatch(t)) return new Navigation(NavKind.Window, "maximize");
        // "Zoom in twice", "next tab three times": the same key, that many times.
        if (Times().Match(t) is { Success: true } many && Numbers.Parse(many.Groups["n"].Value) is >= 2 and <= 20 and var n
            && Fixed(many.Groups["c"].Value, handsFree) is { Kind: NavKind.Keys } key) return key with { Amount = n };
        return null;
    }

    private static string Op(string said) => said[..3] switch
    {
        "clo" or "exi" or "qui" or "shu" or "kil" or "get" => "close",
        "min" or "hid" => "minimize",
        "max" or "ful" => "maximize",
        _ => "restore",
    };

    private static bool Long(string target) => target.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > MostTargetWords;

    /// <summary>"youtube.com" out of "Go to YouTube dot com."; null when no web address was said.</summary>
    private static string? SiteIn(string heard)
    {
        var t = Spaces().Replace(heard.ToLowerInvariant().Trim().TrimEnd('.', '!', '?', ' '), " ");
        t = Dot().Replace(t, ".");
        t = Slash().Replace(t, "/");
        return Address().Match(t) is { Success: true } m ? m.Groups["a"].Value.Replace(" ", "") : null;
    }

    private static bool Modifier(ushort key) => key is 0x11 or 0x10 or 0x12 or 0x5B;

    /// <summary>The keys in "control shift t", "down arrow", "f5"; null when it isn't all keys.</summary>
    private static List<ushort>? ChordOf(string said)
    {
        var words = said.Replace("page down", "pagedown").Replace("page up", "pageup").Replace("print screen", "printscreen")
            .Replace("caps lock", "capslock").Replace("back space", "backspace").Replace("space bar", "space").Replace("double you", "w").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var keys = new List<ushort>();
        foreach (var w in words)
        {
            if (w is "the" or "key" or "arrow" or "and" or "button") continue;
            // "Control plus" is two keys; "control plus s" is Ctrl + S.
            if (w == "plus" && w != words[^1]) continue;
            ushort? k = w switch
            {
                "control" or "ctrl" or "ctl" => 0x11, "shift" => 0x10, "alt" or "alternate" => 0x12, "windows" or "win" => 0x5B,
                "escape" or "esc" => 0x1B, "tab" => 0x09, "enter" or "return" => 0x0D, "space" or "spacebar" => 0x20, "backspace" => 0x08, "delete" or "del" => 0x2E,
                "up" => 0x26, "down" => 0x28, "left" => 0x25, "right" => 0x27, "home" => 0x24, "end" => 0x23,
                "pageup" => 0x21, "pagedown" => 0x22, "capslock" => 0x14, "printscreen" => 0x2C, "insert" => 0x2D,
                "plus" or "equals" => 0xBB, "minus" or "dash" => 0xBD, "zero" => 0x30, "comma" => 0xBC, "period" or "dot" => 0xBE, "slash" => 0xBF,
                _ when w.Length == 1 && char.IsAsciiLetterOrDigit(w[0]) => char.ToUpperInvariant(w[0]),
                _ when w[0] == 'f' && int.TryParse(w[1..], out var f) && f is >= 1 and <= 12 => (ushort)(0x6F + f),
                // After Ctrl or Alt, a letter or digit as the engine spells it: "control see", "control one".
                _ when keys.Any(Modifier) && Spelled(w) is { } letter => letter,
                _ => null,
            };
            if (k is null) return null;
            if (!keys.Contains(k.Value)) keys.Add(k.Value);
        }
        // Several plain keys aren't one press ("press a b"), nor is a lone letter ("press a").
        var plain = keys.Count(k => !Modifier(k));
        if (plain > 1 || keys.Count == 1 && char.IsAsciiLetterOrDigit((char)keys[0]) && keys[0] is >= 0x30 and <= 0x5A) return null;
        return keys;
    }

    /// <summary>The letter or digit key a word stands for when it's said after Ctrl or Alt: "see" is C, "why" is Y, "one" is 1.</summary>
    private static ushort? Spelled(string w) => w switch
    {
        "ay" => 'A', "bee" or "be" => 'B', "see" or "sea" => 'C', "dee" => 'D', "eff" => 'F', "gee" => 'G', "aitch" => 'H', "eye" => 'I', "jay" => 'J',
        "kay" => 'K', "el" or "ell" => 'L', "em" => 'M', "en" => 'N', "oh" => 'O', "pee" or "pea" => 'P', "cue" or "queue" => 'Q', "are" => 'R', "ess" => 'S',
        "tea" or "tee" => 'T', "you" => 'U', "vee" => 'V', "ex" => 'X', "why" => 'Y', "zee" or "zed" => 'Z',
        _ => Numbers.Parse(w) is >= 1 and <= 9 and var digit ? (ushort)('0' + digit) : null,
    };

    /// <summary>What's said while the window switcher is open: which way to go, how far, and when to stop.</summary>
    private static Navigation? InSwitcher(string t)
    {
        // "Okay, next", "Dilo, next please": the lead-in goes when something follows it ("okay" alone picks the window).
        t = SwitcherLead().Replace(t, "").Trim();
        t = SwitcherTail().Replace(t, "").Trim();
        if (t.Length == 0) return null;
        // "Next, next, next."
        if (Nexts().IsMatch(t)) return new Navigation(NavKind.Window, "switcher next", t.Split(' ').Length);
        var times = 1;
        if (SwitcherTimes().Match(t) is { Success: true } m && Numbers.Parse(m.Groups["n"].Value) is { } n and >= 1 and <= 20)
        {
            times = n;
            t = (t[..m.Index] + " " + m.Groups["rest"].Value).Trim();
            // "Two more", "three over": on from here.
            if (t.Length == 0) t = "next";
        }
        if (SwitcherNext().IsMatch(t)) return new Navigation(NavKind.Window, "switcher next", times);
        if (SwitcherBack().IsMatch(t)) return new Navigation(NavKind.Window, "switcher back", times);
        if (SwitcherDown().IsMatch(t)) return new Navigation(NavKind.Window, "switcher down", times);
        if (SwitcherUp().IsMatch(t)) return new Navigation(NavKind.Window, "switcher up", times);
        if (times > 1) return null;
        if (SwitcherSelect().IsMatch(t)) return new Navigation(NavKind.Window, "switcher select");
        if (SwitcherCancel().IsMatch(t)) return new Navigation(NavKind.Window, "switcher cancel");
        return null;
    }

    private const string InTheSwitcher = " in the switcher";

    [GeneratedRegex(@"^(?:(?:and|then|now|please|okay|ok|so|um|uh|yeah|yes|no|alright|" + Phrasing.Dilo + @") )+(?=\S)")] private static partial Regex SwitcherLead();
    [GeneratedRegex(@"(?<=\S)(?: please| now| thanks| thank you)+$")] private static partial Regex SwitcherTail();
    [GeneratedRegex(@"^next(?: next){1,9}$")] private static partial Regex Nexts();
    [GeneratedRegex(@"\s+(?<n>\S+)\s+(?:times|more|windows|over)$|\s+(?<n>once|twice|two|three|four|five|six|seven|eight|nine|ten|\d+)$|^(?<n>two|three|four|five|six|seven|eight|nine|ten|\d+) (?:(?:more|over|times|windows)|(?<rest>back|forward|left|right|to the left|to the right|up|down))$")] private static partial Regex SwitcherTimes();
    [GeneratedRegex(@"^(?:(?:go|move|skip|jump|tab|step|hop|switch)(?: on| over| ahead)? (?:to (?:the )?)?)?(?:the )?(?:next|following)(?: one| window| app| over)?$|^(?:(?:go|move|keep going|step) )?(?:forwards?|right|to the right|over|across)(?: one)?$|^(?:tab|again|keep going|one more|another|another one|skip|skip (?:it|that|this)(?: one)?|not (?:that|this)(?: one)?|one over|over one|more|carry on|continue|go on)$")] private static partial Regex SwitcherNext();
    [GeneratedRegex(@"^(?:(?:go|move|step|jump|hop|switch)(?: back)? (?:to (?:the )?)?)?(?:the )?(?:previous|prior|one before)(?: one| window| app)?$|^(?:(?:go|move|step) )?(?:back|backwards?|left|to the left)(?: one)?$|^(?:last one|back up|one back|go back one|the last one)$")] private static partial Regex SwitcherBack();
    [GeneratedRegex(@"^(?:(?:go|move) )?down(?: one)?$")] private static partial Regex SwitcherDown();
    [GeneratedRegex(@"^(?:(?:go|move) )?up(?: one)?$")] private static partial Regex SwitcherUp();
    [GeneratedRegex(@"^(?:(?:select|choose|pick|open|take|use|i want|i'll take|go with|let's go with|switch to|go to|show|show me|bring up|give me|click|click on|stop on|stop at|yes|yeah|okay|ok) )?(?:it|that|this|(?:that|this) (?:one|window|app)|there)$|^(?:select|choose|pick|open|switch|enter|press enter|hit enter|okay|ok|yes|yeah|yep|yup|yes please|sure|correct|confirm|done|go|go there|stop|stop there|right there|that's it|that's the one|that's right|this is it|perfect|good|let go|release|here|bring it up|open it up)$")] private static partial Regex SwitcherSelect();
    [GeneratedRegex(@"^(?:cancel|cancel (?:that|it|this)|close|close (?:it|this|that)|(?:close|exit|leave|hide|dismiss) (?:the )?(?:menu|switcher|alt tab|alt tab menu|window switcher|app switcher)|never ?mind|forget it|escape|press escape|hit escape|exit|quit|hide|hide it|go away|get out|back out|dismiss|abort|leave it|none|none of them|neither|no thanks|no thank you|stop it)$")] private static partial Regex SwitcherCancel();

    private const string AltTab = @"(?:alt|all|old|out|ault|alternate)\s*ta[bp]";
    // Asked for by name ("alt tab", "the window switcher"), or as the windows that are open ("show my windows").
    // "Windows" alone, "use Windows" and "what's open?" are talk, not this.
    [GeneratedRegex(@"^(?:(?:open|show|bring up|pull up|give me|do|use|start|launch|go to|see|view|activate|get)\s+)?(?:(?:me|up)\s+)?(?:(?:the|my|an|a)\s+)?(?:" + AltTab + @"(?:\s+(?:menu|switcher|screen|view|window|thing))?|windows\s+(?:menu|switcher|list|picker)|window\s+(?:menu|list|picker)|(?:window|app|task|application)\s+switcher|switcher)(?: manually)?$"
        + @"|^(?:open|show|bring up|pull up|give me|see|view|list|display|let me see)\s+(?:(?:me|up)\s+)?(?:(?:the|my|all|all my|all the|all of my|all of the)\s+)?(?:(?:open|running|active)\s+)?(?:windows|apps|programs|applications)$")]
    private static partial Regex Switcher();
    [GeneratedRegex(@"^(?:show me |let me see |tell me |show )(?:what(?:'s| is|s) open|what i have open|what (?:windows|apps) (?:are open|i have open))$|^(?:what|which) (?:windows|apps|programs) (?:are|is) (?:open|running)$|^what (?:windows|apps) do i have open$|^(?:show me )?(?:the |all the |my )?(?:windows|apps) i have open$"
        + @"|^switch apps$|^(?:switch|cycle|flip|go|browse|tab|look) (?:between|through)(?: (?:my|the|all my|all the|open))* (?:windows|apps|programs)$|^(?:let me )?(?:pick|choose|select) (?:a|an|another) (?:window|app)$")]
    private static partial Regex SwitcherAsked();
    [GeneratedRegex(@"^" + AltTab + @"\b")] private static partial Regex AltTabFirst();

    private static string Words(string s) => Spaces().Replace(NotWords().Replace(s.ToLowerInvariant().Replace('’', '\''), " "), " ").Trim();

    /// <summary>Lowercase words only, without "okay", "please" and the like around them, and with the engine's usual slips put right.</summary>
    private static string Plain(string s, bool handsFree = false)
    {
        var t = Lead().Replace(Words(s), "");
        t = (handsFree ? TailMore() : Tail()).Replace(t, "").Trim();
        // "Squirrel" and "scrawl" for scroll, "alt tap" for alt tab.
        t = ScrollSaid().Replace(t, "scroll");
        t = ScrollingSaid().Replace(t, "scrolling");
        return AltTap().Replace(t, "alt tab");
    }

    [GeneratedRegex(@"[^\p{L}\p{N}' ]+")] private static partial Regex NotWords();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"^(?:(?:hey|okay|ok|" + Phrasing.Dilo + @"|now|please|then|and|can you|could you) )+")] private static partial Regex Lead();
    [GeneratedRegex(@"(?: please| for me| now)+$")] private static partial Regex Tail();
    [GeneratedRegex(@"(?<=\S)(?: please| for me| now| right now| thanks| thank you| real quick| if you can| if you could| if you would| would you| will you)+$")] private static partial Regex TailMore();
    [GeneratedRegex(@"^(?:squirrel|scrawl|stroll|scrolled|scrawled|scrolls|scrol|skroll)\b")] private static partial Regex ScrollSaid();
    [GeneratedRegex(@"\b(?:squirrell?ing|scrawling|strolling)\b")] private static partial Regex ScrollingSaid();
    [GeneratedRegex(@"\balt tap\b")] private static partial Regex AltTap();
    [GeneratedRegex(@"^\W*(?:(?:okay|ok|dilo|now|then|and|please)[\s,.]+)*(?:type|typed|dictate|write (?:down|this down|this)|jot down|note down|enter the (?:text|words?))(?: the words?)?[\s,:.]+(?<t>\S.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex TypeThis();
    [GeneratedRegex(@"[\s,.;]+(?:and |and,? then |then |in )(?:type|write|say)[\s,:]+(?<t>\S.*)$|[.,;]\s*type[\s,:]+(?<t>\S.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline)] private static partial Regex ThenType();
    [GeneratedRegex(@"^(?:(?<v>click|double click|right click|press|tap|hit|push|open|number|choose|select|pick|go to|go with|use|option|choice)(?: on)? )?(?:number |option )?(?<n>[\w ]+)$")] private static partial Regex Mark();

    private const string HandsFree = @"(?:the )?hands? ?free(?: mode)?";
    [GeneratedRegex(@"^(?:(?:turn on|switch on|start|begin|go|go to|go into|enter|switch to|use|enable|activate) )?" + HandsFree + @"(?: on)?$|^(?:turn|switch|put) " + HandsFree + @" on$|^(?:start|keep|begin|resume) listening$")] private static partial Regex HandsOn();
    [GeneratedRegex(@"^(?:turn off|switch off|shut off|stop|leave|exit|end|quit|disable|deactivate|cancel|close|kill|get out of|no more|done with) " + HandsFree + @"$|^" + HandsFree + @" off$|^(?:turn|switch|shut) " + HandsFree + @" off$")] private static partial Regex HandsOff();
    [GeneratedRegex(@"^(?:you can )?(?:stop|quit|no more|done) listening(?: to me)?$|^don't listen(?: to me)?(?: any ?more)?$|^listening off$")] private static partial Regex StopListening();
    [GeneratedRegex(@"^(?:go (?:back )?to sleep|(?:take a )?nap|sleep(?: mode| now)?|pause listening|snooze|stand ?by|go on stand ?by|mute yourself|ignore me(?: for (?:now|a bit|a while|a minute|a second|a sec))?)(?: " + Phrasing.Dilo + ")?$")] private static partial Regex Sleep();
    [GeneratedRegex(@"^wake(?: up| back up)?(?: " + Phrasing.Dilo + @")?$|^(?:you can )?(?:start listening again|listen again|resume listening|come back|i'm back|im back|are you there|you there|unmute|unmute yourself)$|^" + Phrasing.Dilo + "$")] private static partial Regex Wake();
    [GeneratedRegex(@"^(?:start|begin|resume|go to|go into|switch to|enter|turn on|use) (?:typing|dictating|dictation|writing)(?: mode)?$|^(?:typing|dictation|dictate|writing) mode(?: on)?$|^(?:typing|dictation) on$|^take (?:a note|dictation|a memo|this down|notes)$|^(?:let me|i want to|i'd like to|i wanna|i'm going to|i'm gonna|i need to|let's) (?:type|dictate|write)(?: something| now| this)?$|^(?:type|write|dictate) (?:what|everything) i say$|^dictate(?: this| something)?$")] private static partial Regex StartType();
    [GeneratedRegex(@"^(?:stop|end|finish|finished|done|quit|exit|leave|no more|turn off|i'm done|im done|i am done|done with|enough) (?:typing|dictating|dictation|writing)(?: mode)?$|^(?:typing|dictation) off$|^command mode$|^commands? only$|^(?:back to|go to|go back to|switch to|switch back to|return to|enter) (?:command mode|commands)$")] private static partial Regex StopType();

    [GeneratedRegex(@"^(?:show|display|give me|see|number|label|list|bring up|pull up|put up|turn on|let me see)(?: me)?(?<all> all| every)?(?: of)?(?: the| my)? (?<k>numbers?|labels|buttons|links|boxes|fields|text boxes|text fields|tabs|menus|options|hints|everything)(?: numbers?)?(?: again| on (?:the )?screen)?$|^what can i (?:click|say|press|tap|select)(?: here| on)?$|^(?:what's|what is) clickable(?: here)?$|^where can i click$|^show (?:me )?what i can click(?: on)?$|^(?<e>number|label) (?:everything|the screen|the page|all of it|it all)$|^put (?<k>numbers|labels) on (?:the screen|everything|the page|things|it)$|^(?<k>numbers|labels) on$")] private static partial Regex ShowNumbers();
    [GeneratedRegex(@"^(?:the )?(?<k>numbers|labels)$")] private static partial Regex BareNumbers();
    [GeneratedRegex(@"^(?:show|display|bring up|pull up|give me|open|turn on|put up|use)(?: me)?(?: the| a)? (?:mouse |screen |click )?grid$|^mouse grid$|^grid on$")] private static partial Regex ShowGrid();
    [GeneratedRegex(@"^(?:hide|remove|close|clear|dismiss|get rid of|turn off|take away|lose|kill|cancel|stop showing|no more|exit)(?: the| all(?: the)?)? (?:numbers?|labels|grid|areas?|hints)$|^(?:numbers?|labels|grid) off$|^take (?:the )?(?:numbers|labels|grid) (?:away|off)$|^make (?:the )?(?:numbers|labels|grid) go away$")] private static partial Regex HideMarks();
    // With numbers on the screen, these are about them.
    [GeneratedRegex(@"^(?:cancel|cancel (?:that|it)|never ?mind|forget it|hide|hide (?:them|it|that|those)|go away|dismiss|close|close (?:them|it)|exit|escape|none|none of (?:them|those|these)|neither|no thanks|get rid of (?:them|those)|clear|clear them)$")] private static partial Regex Dismiss();

    // How far: "a little", "a lot", "three times", "a page".
    private const string HowFar = @"(?<a> a (?:little|tiny|wee|small|teeny)(?: bit)?(?: more| further)?| (?:just )?a (?:bit|touch|tad|smidge)(?: more| further)?| slightly| a lot(?: more| further)?| a bunch| a ton| some more| some| more| further| farther| way down| way up| a long way| far| fast| (?:a|one) page| half (?:a |the )?(?:page|screen)| (?:by )?(?<n>\w+) (?:times|pages?|screens?|notches|clicks)| twice| once| a (?:few|couple|couple of) (?:times|pages)| again)?";
    private const string OfThePage = @"(?: (?:on |in )?(?:the|this) (?:page|screen|window|document|list|chat))?";
    [GeneratedRegex(@"^scroll(?: it| this| the (?:page|screen|window|document|list|chat))?(?<pre>(?: back| on| further| farther| a (?:little|bit)(?: bit)?(?: more| further)?| (?:some )?more| way)*?)(?: to the)? (?<d>down|up|left|right|downwards?|upwards?)" + OfThePage + HowFar + "$")] private static partial Regex Scroll();
    [GeneratedRegex(@"^(?:go|move|head|slide|nudge|pan)(?: it| the (?:page|screen|window))?(?<pre>(?: back| on| further| farther| a (?:little|bit)(?: bit)?(?: more| further)?| (?:some )?more| way)*?) (?<d>down|up|lower|higher)" + OfThePage + HowFar + "$")] private static partial Regex GoScroll();
    [GeneratedRegex(@"^(?<pre>(?:a (?:little|bit)(?: bit)? )?(?:further|farther|more|way) )?(?<d>down|up)" + HowFar + "$")] private static partial Regex BareScroll();
    private const string Slowly = @"(?:(?:very |really |real |nice and )?(?<p>slowly|slow|gently|gradually|fast|faster|quickly|quick))";
    private const string OnAndOn = @"(?:continuously|smoothly|steadily|automatically|non ?stop|forever|by itself|on its own|(?:un)?til i (?:say|tell you to) (?:stop|so)|till i (?:say|tell you to) stop|and keep (?:going|scrolling)|and don't stop|without stopping)";
    [GeneratedRegex(@"^(?:(?:just )?(?:keep|start|begin|continue|resume)(?: on)? (?:scrolling|to scroll)|keep it scrolling|let it scroll|don't stop scrolling)(?: (?<d>down|up))?(?: " + Slowly + ")?(?: " + OnAndOn + ")?$"
        + @"|^(?:(?:start|turn on|begin|use|enable) )?(?:auto ?scroll(?:ing)?|automatic scroll(?:ing)?|continuous scroll(?:ing)?)(?: on)?(?: (?<d>down|up))?(?: " + Slowly + ")?$"
        + @"|^scroll(?: (?<d>down|up))?(?: the page)? (?:(?:very |really |real |nice and )?(?<p>slowly|slow|gently|gradually|quickly)(?: " + OnAndOn + ")?|" + OnAndOn + ")$"
        + @"|^scroll (?<p>slowly|gently|gradually) (?<d>down|up)$|^(?<p>slowly|gently|gradually) scroll(?: (?<d>down|up))?$"
        + @"|^(?:keep going|keep moving|keep on going) (?<d>down|up)(?: " + Slowly + ")?$", RegexOptions.ExplicitCapture)]
    private static partial Regex Glide();
    private const string PageOf = @"(?: of (?:the|this|that|my) (?:page|document|doc|window|list|screen|file|chat|conversation|thread|email|article|site|website|web ?page|text|feed))?";
    [GeneratedRegex(@"^(?:scroll|go|jump|skip|move|head|take me|bring me|get me|return)(?: (?:right|all the way|straight|back|on|up|down))* to (?:the )?(?:very )?(?<d>top|bottom|beginning|start|end)" + PageOf + @"$|^(?:scroll|go|jump|move) (?:back )?all the way (?:back )?(?<d>up|down)$")] private static partial Regex ScrollEnd();
    // With the command key the verb can go: "back to the top", "all the way down", "top of the page".
    [GeneratedRegex(@"^(?:(?:right|all the way|straight|back|on|up|down) )*to (?:the )?(?:very )?(?<d>top|bottom|beginning|start|end)" + PageOf + @"$|^all the way (?:back )?(?<d>up|down)$|^(?:the )?(?:very )?(?<d>top|bottom) of (?:the|this) (?:page|document|window|list|screen|chat)$")] private static partial Regex ScrollEndMore();

    // One list of words for each thing asked for; every command that takes the verb uses it.
    private const string OpenIt = @"open(?: up)?|launch|start(?: up)?|run|fire up|boot up|load(?: up)?|bring up|pull up";
    private const string MakeOne = @"(?:(?:" + OpenIt + @"|make|create|add|give me|get me|i need|i want)(?: up)? )?(?:a |an |another |one more |me a )?";
    private const string CloseIt = @"close(?: out(?: of)?| down)?|shut|exit(?: out of)?|quit|kill|get out of|get rid of";
    private const string AWindow = @"(?:window|app|program|application|screen)";
    private const string ThisOne = @"(?: (?:the|this|that|my))?(?: (?:current|active))?";
    private const string GoTo = @"(?:(?:go|switch|move|jump|skip|change|flip|hop|cycle)(?: back| over| on)? (?:to )?)?";
    // What's marked in the text: "that", "the selection", "what's highlighted".
    private const string Marked = @"(?:that|it|this|these|those|them|(?:the |this |that |my )?(?:selection|highlight|(?:selected|highlighted|marked)(?: (?:text|part|bit|words?|section|stuff|area|line|sentence|paragraph))?|text)|(?:what's|what is|what i|what i've|whatever is|whatever's|everything that's|everything i) (?:selected|highlighted))";

    [GeneratedRegex("^" + MakeOne + @"(?:new |fresh |blank |another |empty )+(?:browser )?tab$|^(?:open|add|create|make) (?:a|another|one more) tab$|^another tab$")] private static partial Regex NewTab();
    [GeneratedRegex(@"^(?:" + CloseIt + ")" + ThisOne + " tab$")] private static partial Regex CloseTab();
    [GeneratedRegex(@"^(?:reopen|re open|restore|unclose)(?: (?:the|that|my))?(?: (?:last|closed|previous|recently closed))* tab$|^bring (?:back )?(?:the |that |my )?(?:last |closed )*tab(?: back)?$|^get (?:the |that |my )(?:last |closed )*tab back$|^(?:open|reopen|bring back|restore) (?:the |that )?(?:tab|one) (?:that )?i (?:just )?closed$|^undo (?:close|closing|closed) (?:the |that )?tab$|^undo (?:the |that )?(?:tab close|closed tab)$")] private static partial Regex ReopenTab();
    [GeneratedRegex("^" + GoTo + @"(?:the )?next tab(?: over)?$|^(?:(?:go|move|switch) )?(?:one )?tab (?:over|forward|to the right|right)$|^(?:the )?tab (?:on|to) the right$")] private static partial Regex NextTab();
    [GeneratedRegex("^" + GoTo + @"(?:the )?(?:previous|last|prior) tab$|^(?:go )?back (?:a|one) tab$|^(?:(?:go|move|switch) )?(?:one )?tab (?:back|backwards?|to the left|left)$|^(?:the )?tab (?:on|to) the left$")] private static partial Regex PreviousTab();
    [GeneratedRegex("^" + MakeOne + @"(?:new |fresh |another |blank )+(?:browser )?window$")] private static partial Regex NewWindow();
    [GeneratedRegex(@"^(?:(?:" + OpenIt + @"|go|give me|i need|use|switch to|enter|turn on) )?(?:to )?(?:a |an |the )?(?:new )?(?:incognito|in private|inprivate|private(?= ))(?: browsing| browser)?(?: mode| window| tab| session)?$")] private static partial Regex PrivateWindow();
    [GeneratedRegex(@"^redo(?: (?:that|it|this|the last (?:one|change|thing|action|edit)))?$|^undo (?:the |that )?undo$")] private static partial Regex Redo();
    [GeneratedRegex(@"^(?:go|navigate|head|move|take me|get me|bring me)(?: on)? back(?: (?:a|one) page| to the (?:previous|last) page| one)?$|^(?:(?:go|return|navigate|back) to )?(?:the )?previous page$|^back (?:a|one) page$|^(?:go|navigate) backwards?$")] private static partial Regex GoBack();
    [GeneratedRegex(@"^(?:go|navigate|head|move|take me)(?: on)? forwards?(?: (?:a|one) page| one)?$|^forwards? (?:a|one) page$")] private static partial Regex GoForward();
    [GeneratedRegex(@"^(?:hard |force |full )?(?:refresh|reload|re load)(?: (?:the|this|that|my))?(?: (?:page|tab|site|website|browser|screen|window|it|this|that))?$|^hit (?:refresh|reload)$")] private static partial Regex Refresh();
    [GeneratedRegex(@"^(?:(?:go to|click(?: on)?|focus(?: on)?|select|open|jump to|highlight|put (?:the |my )?cursor in) )?(?:the )?(?:address|url|location) (?:bar|box|field)$|^(?:go to|focus|select) the url$")] private static partial Regex AddressBar();
    [GeneratedRegex(@"^zoom(?: it| the page)? (?<d>in|out)(?: (?:a little|a bit|a little bit|more|some more|a bit more|a little more|again|once))?$|^magnify$")] private static partial Regex Zoom();
    [GeneratedRegex(@"^(?:reset|restore|undo|clear)(?: the)? zoom(?: level)?$|^zoom (?:reset|back to normal|to normal|to 100 percent|to 100)$|^(?:normal|default|actual) (?:zoom|size)$")] private static partial Regex ZoomReset();
    [GeneratedRegex(@"^(?:(?:go|move) )?page ?(?<d>down|up)$")] private static partial Regex PageKey();
    [GeneratedRegex("^copy(?: " + Marked + @")?(?: (?:to|onto) (?:the |my )?clipboard)?$")] private static partial Regex Copy();
    [GeneratedRegex(@"^cut(?: (?:that|it|this|these|those|them))?(?: (?:to|onto) (?:the |my )?clipboard)?$")] private static partial Regex Cut();
    [GeneratedRegex(@"^paste(?: (?:that|it|this|the text|the clipboard|my clipboard|what i copied|what's copied|what i just copied|from (?:the |my )?clipboard))?(?: (?:here|in|in here|there|in there|right here))?$")] private static partial Regex Paste();
    [GeneratedRegex(@"^(?:select|highlight) (?:all|everything|it all|all of it|all of this|all of that|the whole thing|all (?:the |of the |this |of this )?text|the (?:whole|entire) (?:page|document|text|message|file)|everything (?:here|on (?:the|this) page))$")] private static partial Regex SelectAll();
    [GeneratedRegex(@"^save(?: (?:it|this|that|changes|progress|(?:the|this|that|my) (?:file|document|doc|work|changes|progress|page)|file))?$")] private static partial Regex Save();
    [GeneratedRegex(@"^(?:(?:" + OpenIt + @"|show|show me|click|click on|press|hit|go to|give me) )?(?:the |my )?(?:start|windows start) menu$|^(?:open|click|press|hit) (?:the )?start(?: button)?$")] private static partial Regex StartMenu();
    [GeneratedRegex(@"^(?:show|show me|go to|take me to|see|view|reveal|display|get to|back to|go back to|switch to|let me see)(?: the| my)? desktop$|^(?:minimi[sz]e|hide) (?:everything|all|all (?:the |my |of the |of my )?windows|every window|all (?:the |my )?apps)$")] private static partial Regex Desktop();
    [GeneratedRegex("^" + GoTo + @"(?:the |my )?(?:next|other|last|previous|prior) (?:window|app|program|application)$|^switch windows?$")] private static partial Regex OtherWindow();
    [GeneratedRegex(@"^(?:(?:open|show|show me|bring up|pull up|go to|launch) )?(?:the )?task view$")] private static partial Regex TaskView();
    private const string AScreen = @"(?:monitor|moniter|screen|display)s?";
    private static readonly string[] ScreenOrdinals = ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "1st", "2nd", "3rd", "4th", "5th", "6th", "7th", "8th", "9th"];
    // "The other monitor", "my left screen", "monitor two", "the second display", "the screen on the right".
    private const string WhichScreen = @"(?:(?:the|my|your|that|a) )?(?:(?<w>other|next|another|opposite|different|left|right|top|upper|bottom|lower|main|primary|big|bigger|biggest|large|larger|laptop|built in|first|second|third|fourth|fifth|sixth|seventh|eighth|ninth|[1-9](?:st|nd|rd|th))(?: hand| side)? " + AScreen
        + "|" + AScreen + @" (?:number )?(?<n>one|two|to|too|three|four|five|six|seven|eight|nine|[1-9])|" + AScreen + @" (?:(?:on|to) (?:the|my) )?(?<w>left|right|above|below))";
    [GeneratedRegex(@"^(?:(?:move|send|put|throw|drag|bring|shift|switch|push|slide|pop|toss|take|place|shove|swap|flip|go)(?: (?<o>.+?))?? )?(?:(?:on )?over |across |back )?(?:(?:to|onto|on|into|in) )?" + WhichScreen + "$")] private static partial Regex ToScreen();
    [GeneratedRegex(@"^(?:swap|switch|change|flip|toggle|trade)(?: (?:the|my))? " + AScreen + "$")] private static partial Regex SwapScreens();
    [GeneratedRegex(@"^(?:(?:the|this|that|my|current|active) )*(?:window|app|program|one|it|this|that|thing)?$")] private static partial Regex TheFront();
    [GeneratedRegex(@"^(?:the |my )|(?: window| app| program)$")] private static partial Regex WindowWord();
    private const string ToTheSide = @"(?: over)?(?: (?:to|on|onto))?(?: the)? (?<d>left|right)(?: (?:side|half|edge))?(?: of (?:the|my) (?:screen|monitor|display))?$";
    [GeneratedRegex(@"^(?:snap|dock|tile|pin)(?: (?:the|this|that|my))?(?: (?:window|app|it|this|that|one))?" + ToTheSide)] private static partial Regex Snap();
    [GeneratedRegex(@"^(?:move|put|send|push|throw|shove|place|drag|slide) (?:(?:the|this|that|my) )?(?:window|app|it|this|that)" + ToTheSide)] private static partial Regex SnapIt();
    [GeneratedRegex(@"^(?:(?:go|move|jump|tab) )?(?:back )?(?:to )?(?:the )?(?:previous|last|prior) (?:field|box|input|cell)$|^(?:tab back(?:wards?)?|back tab)$|^(?:go |tab |move )?back (?:a|one) (?:field|box|input|cell)$")] private static partial Regex PreviousField();
    [GeneratedRegex(@"^(?:" + CloseIt + ")" + ThisOne + " " + AWindow + @"$|^close (?:it|this|that|this one|that one)(?: down| out)?$|^(?:exit|quit|shut) (?:this|that|this one|that one)(?: down)?$|^close (?:out of|out|down) (?:it|this|that)$")] private static partial Regex Closed();
    [GeneratedRegex(@"^(?:minimi[sz]e|shrink|collapse|tuck away|put away)" + ThisOne + " " + AWindow + @"$|^minimi[sz]e(?: (?:it|this|that|this one))?$|^(?:put|send|drop|tuck) (?:it|this|that|the window|this window) (?:down|away|(?:to|in) the task ?bar|out of the way)$|^get (?:it|this|that|the window|this window) out of (?:the|my) way$")] private static partial Regex Minimized();
    [GeneratedRegex(@"^hide" + ThisOne + " " + AWindow + @"$|^hide (?:it|this|that)$")] private static partial Regex Hidden();
    [GeneratedRegex(@"^(?:maximi[sz]e|enlarge|expand|blow up)" + ThisOne + " " + AWindow + @"$|^maximi[sz]e(?: (?:it|this|that|this one))?$|^(?:make|put) (?:this|it|that|the window|this window|the app)(?: go)? (?:full ?screen|full size|maximized|fill the (?:whole )?screen|take up the (?:whole|full|entire) screen)$|^(?:(?:go|enter|switch to|use) )?full ?screen(?: mode)?$|^full ?screen" + ThisOne + @" (?:window|app|program|application|screen|it|this|that)$|^fill the (?:whole )?screen$|^make (?:this|the|that) (?:window|app) (?:bigger|larger|as big as (?:possible|it goes))$")] private static partial Regex Maximized();
    [GeneratedRegex(@"^(?:restore|un ?maximi[sz]e|un ?minimi[sz]e)" + ThisOne + @" (?:window|app|program|application|screen|it|this|that|down)$|^(?:exit|leave|get out of|stop|end|quit|turn off|close|escape) (?:the )?full ?screen(?: mode)?$|^(?:make|put) (?:it|this|that|the window) (?:normal size|normal|windowed|back to normal|not full ?screen)$|^windowed(?: mode)?$|^un ?maximi[sz]e$")] private static partial Regex Restored();
    [GeneratedRegex(@"^make (?:it|this|that|the window|this window) (?:big|huge|large|full|full size|as big as (?:possible|it goes)|fill the (?:whole )?screen|take up the (?:whole|full|entire) screen)$|^(?:go|make it) (?:big|full)$|^max(?: it| it out| this)?$")] private static partial Regex MaximizedMore();
    [GeneratedRegex(@"^(?<c>.+?) (?:(?<n>\w+) times|(?<n>twice))$")] private static partial Regex Times();

    [GeneratedRegex(@"^(?:press|hit|push|tap|strike)(?: the)? (?<k>.+?)(?: (?<n>\w+) times| (?<n>twice))?$")] private static partial Regex Press();
    [GeneratedRegex(@"^(?:the )?(?<k>.+?)(?: (?<n>\w+) times| (?<n>twice))?$")] private static partial Regex BareKeys();
    [GeneratedRegex(@"\barrow\b| key$|^f\d{1,2}$|^space ?bar$")] private static partial Regex NamedKey();
    private static readonly string[] Ordinals = ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "1st", "2nd", "3rd", "4th", "5th", "6th", "7th", "8th"];
    [GeneratedRegex(@"^(?:(?:(?:go|switch|move|jump|skip|change|flip|hop)(?: over)? to|open|select|show|show me|click|click on|pull up|bring up|take me to) )?(?:the )?(?:tab (?:number )?(?<n>\w+)|(?<o>first|second|third|fourth|fifth|sixth|seventh|eighth|1st|2nd|3rd|[4-8]th) tab)$")] private static partial Regex Tab();

    private const string SaidFirst = @"^\W*(?:(?:okay|ok|dilo|please|now)[\s,]+)*";
    private const string TheWeb = @"(?:google|the web|the internet|the net|online)";
    // The words that ask for a search, then what to search for. <w> marks the ones that can only mean the web.
    [GeneratedRegex(SaidFirst + @"(?:"
        + @"(?<w>google search(?! (?:is|was|has|had|will|results?|engine|console|bar|box|history)\b)(?: for| of| on| about)?"
        + @"|(?:(?:do|run|make|start|pull up|bring up|open|give me) )?(?:a |an )?(?:quick )?(?:google|web|internet|online) search(?: for| on| about| of)?)"
        + @"|(?<w>search(?: it)?(?: up| for)? (?:(?:on|in|with|using) )?" + TheWeb + @"(?: for| about)?)"
        + @"|(?<w>look(?: it)? up (?:on|in|with|using) " + TheWeb + @")"
        + @"|(?<w>ask google(?: about| for)?|(?:see )?what(?: does|'s|’s) google (?:say|says|have|think)(?: about| on)?)"
        + @"|(?<w>google)(?!'s)(?! (?:is|was|has|had|will|says|said|announced|docs|drive|maps|calendar|sheets|chrome|meet|and|or|search (?:is|was|has|had|will|results?|engine|console|bar|box|history))\b)"
        + @"|(?:(?:do|run|make|pull up|bring up) (?:a |another )?(?:quick )?)?search(?: it up| for| up)?"
        + @"|(?<look>look(?: it)? up)"
        + @")(?<gap>[\s,.:;!?]+)(?<q>[\p{L}\p{N}""'“].*)$", RegexOptions.IgnoreCase)] private static partial Regex SearchFor();
    // With the command key: "find blue shoes online", "find out what week it is", "look blue shoes up".
    [GeneratedRegex(SaidFirst + @"(?:(?:find|look for)\s+(?<q>\S.*? (?:online|on google|on the web|on the internet))|find out(?<gap>[\s,.:;!?]+)(?<q>\S.*)|look (?!up\b)(?<q>\S.*?) up(?<w> (?:online|on google|on the web|on the internet))?)$", RegexOptions.IgnoreCase)] private static partial Regex SearchMore();
    [GeneratedRegex(@" (?:online|on google|on the web|on the internet|on the net|in google|with google|using google)$", RegexOptions.IgnoreCase)] private static partial Regex Online();
    [GeneratedRegex(@"^(?:at|to|from|and|toward|towards|into|there|here|when|as|while|because|but|then)\b", RegexOptions.IgnoreCase)] private static partial Regex LookingUp();
    [GeneratedRegex(@"^(?:the|a|an|my|your|our|his|her|their|this|that) \w+(?: \w+)? (?:is|are|was|were|has|had|will|would|never|always|isn't|wasn't|can|could)\b", RegexOptions.IgnoreCase)] private static partial Regex Sentence();
    [GeneratedRegex(@"^(?:what|what's|who|who's|whom|whose|when|where|where's|why|how|how's|which|is|are|was|were|do|does|did|can|could|should|will|would|the|a|an|my|our|your|best|top|cheap|cheapest|nearest|closest|good|new|latest|free|easy)\b")] private static partial Regex EverydayWord();
    [GeneratedRegex(@"[\s,]+(?:please|for me)$", RegexOptions.IgnoreCase)] private static partial Regex AskedNicely();
    private const string APage = @"(?:this|the|that|my) (?:page|document|doc|window|site|website|web ?page|article|file|pdf|email|chat|conversation|thread|tab|screen|text)";
    [GeneratedRegex(SaidFirst + @"(?:find|search for|look for|locate)\s+(?!out\b)(?:the words? )?(?<q>\S.*?) (?:(?:on|in|within|inside) " + APage + @"|(?:on|in) here)$"
        + "|" + SaidFirst + @"(?:search|look|find|check)(?: through| in| on| within)? " + APage + @" for\s+(?:the words? )?(?<q>\S.*)$"
        + "|" + SaidFirst + @"find (?:on|in) (?:this |the )?page[\s,:]+(?<q>\S.*)$", RegexOptions.IgnoreCase)] private static partial Regex FindHere();

    [GeneratedRegex(@"^(?<v>double click|double tap|double press|right click|right tap|left click|single click|click|clique|clic|klick|clicked|press|push|hit|tap|choose|select|pick)(?: on| at)?(?: (?:the|my))?(?<t>(?: .+)?)$")] private static partial Regex Click();
    // With the command key: "tick remember me", "check the box", "toggle dark mode".
    [GeneratedRegex(@"^(?<v>tick|untick|check|uncheck|toggle|touch)(?: on)?(?: (?:the|my))? (?<t>.+)$")] private static partial Regex ClickMore();
    [GeneratedRegex(@"(?:^| )(?:(?<two>twice|two times|2 times)|once|one time)$")] private static partial Regex ClickCount();
    [GeneratedRegex(@"^(?:(?:open|show|bring up|pull up|get) )?(?:the )?(?:context|right click) menu(?: (?:for|on|of) (?:the |my )?(?<t>.+))?$")] private static partial Regex ContextMenu();
    [GeneratedRegex(@"^(?:go(?: over| back)? (?:to|on to|onto|on|into|in)|switch (?:over |back )?to|open(?: up)?|launch|bring up|pull up|take me to|get me to|bring me to|jump to|head (?:over )?to|navigate to|focus(?: on)?|visit)(?: (?:the|my|a|an))? (?<t>.+)$")] private static partial Regex Go();
    // With the command key: "start Chrome", "show me Chrome", "flip over to Chrome", "back to Chrome".
    [GeneratedRegex(@"^(?:start(?: up)?|run|fire up|boot up|load(?: up)?|show(?: me)?|let me see|display|activate|(?:move|change|flip|swap|hop|skip|pop|jump|go|switch|get)(?: (?:over|back|on))* to|return to|back to|over to|browse to|go visit)(?: (?:the|my|a|an))? (?<t>.+)$")] private static partial Regex GoMore();
    // "Bring Chrome up", "pull the calculator up", "put Chrome in front".
    [GeneratedRegex(@"^(?:bring|pull|open|put|get)(?: (?:the|my))? (?<t>.+?) (?:up|back up|to the front|forward|in front|on top|into focus|on screen|on the screen)$")] private static partial Regex BringUp();
    [GeneratedRegex(@"^(?:find|locate|look for|search for|show me|get)(?: (?:the|my))? (?<t>.+)$")] private static partial Regex FindChat();
    // "Open a new Claude window", "new Chrome tab", "open Chrome in a new window", "open a new window in Chrome".
    [GeneratedRegex("^" + MakeOne + @"(?:new |another |fresh )(?:(?<t>.+?) (?<w>window|tab)|(?<w>window|tab) (?:in|of|for|on|with|to) (?:the |my )?(?<t>.+))$|^(?:" + OpenIt + @")(?: up)? (?:the |my )?(?<t>.+?) (?:in|on) (?:a |another )?(?:new |another |separate )(?<w>window|tab)$")] private static partial Regex NewOf();
    [GeneratedRegex(@"^(?:" + OpenIt + @")\b")] private static partial Regex OpenVerb();
    [GeneratedRegex(@"(?<=^(?:open|switch|go|close|reopen)) up | the current | current | the active ")] private static partial Regex Filler();
    [GeneratedRegex(@"^(?:(?:chat|conversation|channel|thread|dm) (?:with|called|named|for|about) (?:the )?(?<c>.+)|(?<c>.+?)(?:'s)? (?:chat|conversation|channel|thread|dms?))$")] private static partial Regex ChatName();
    // "Close Chrome", "minimize the Word window".
    [GeneratedRegex(@"^(?<o>close|quit|exit|minimi[sz]e|maximi[sz]e) (?:the |my )?(?<t>.+?)(?: window| app)?$")] private static partial Regex WindowOf();
    [GeneratedRegex(@"^(?<o>close out of|close out|close down|shut|kill|exit out of|get out of|hide|restore) (?:the |my )?(?<t>.+?)(?: window| app| program| application)?$")] private static partial Regex WindowOfMore();
    private const string AChat = @"(?:chat|conversation|thread|convo)";
    [GeneratedRegex("^" + MakeOne + @"(?:brand new |new |fresh |another |blank )+" + AChat + @"(?: (?:in|with|on|for|inside) (?:the |my )?(?<t>.+))?$|^" + MakeOne + @"(?:brand new |new |fresh )+(?<t>.+?) " + AChat + @"$|^(?:begin|kick off) (?:a |an )?(?:brand new |new |fresh )+" + AChat + @"(?: (?:in|with|on) (?:the |my )?(?<t>.+))?$|^(?:start|begin|open) (?:a|an) " + AChat + @" (?:in|with|on) (?:the |my )?(?<t>.+)$")] private static partial Regex NewChat();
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
