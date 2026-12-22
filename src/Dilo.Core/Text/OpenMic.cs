using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>
/// What a microphone that's always on may act on when nobody is plainly talking to Dilo. People talk to colleagues, take
/// phone calls, a video plays: "close enough", "open the door for him", "go to the store later" and "I'll send it
/// tomorrow" are not for the computer. So here only a whole phrase that is plainly an order counts:
/// <list type="bullet">
/// <item>it starts with the verb ("scroll down", "open Chrome"), after at most "okay", "please" or "can you". Wrapped in
/// "I want to", "let's", "you can" or an answer ("yes", "no", "sure") it's talk, and so is a question ("Open Teams?");</item>
/// <item>it's in the plain words the dictation key also knows. The looser ways of saying things ("another window",
/// "shut Chrome", "hit Send", "look up the number") wait until Dilo is being talked to, unless what they do loses nothing;</item>
/// <item>what it opens, goes to or closes is named like a thing on a computer: a name and nothing after it ("Chrome",
/// "Google Maps", one of the person's own words) or "the … window/page/button/chat". "Close the deal", "switch to
/// decaf", "go to Chicago next week" and "bring up the Henderson thing" name nothing here;</item>
/// <item>nobody else is in it: "your", "him", "her", "them", "me" mean it's said to a person;</item>
/// <item>one word ("Back.", "Copy.", "Enter.") and a verb with only "it" or "that" ("Send it.", "Copy that.") could be
/// about anything, and so can "close the window": they count once Dilo is being talked to;</item>
/// <item>what changes or takes back what was written ("delete the last sentence", "undo that", "scratch that") counts
/// right after writing, not cold: by then it would land on the person's own work.</item>
/// </list>
/// Said to Dilo by name ("Dilo, another window") it's a command however it's put, as with the command key.
/// </summary>
internal static partial class OpenMic
{
    /// <param name="follows">A later step of several said in one breath ("go to Chrome and close it"): the first one
    /// already made it an order, so "it" and short forms are fine.</param>
    /// <param name="step">One of several steps, already taken apart.</param>
    public static VoiceCommand Parse(string heard, IReadOnlyCollection<string>? ownWords, bool marksShown, bool switcher, VoiceCommand? again, bool follows = false, bool step = false)
    {
        if (heard.Length > 600) return VoiceCommand.None;
        VoiceCommand Loose(string text) => Commands.Parse(text, ownWords, marksShown, handsFree: true, switcher: switcher, again: again);
        if (ByName(heard)) return Loose(heard);
        if (Order(heard) is not { } said) return VoiceCommand.None;
        var command = Loose(said);
        if (command.Kind == CommandKind.None) return command;
        var go = command.Go;
        var t = Plain(said);

        // The answer to a question Dilo asked: a number while numbers are up, "next" and "select" in the window switcher.
        if (marksShown && go is { Kind: NavKind.Number or NavKind.Hide }) return command;
        if (go is { Kind: NavKind.Window } && go.Target.StartsWith("switcher ", StringComparison.Ordinal) && (switcher || t.EndsWith(" in the switcher", StringComparison.Ordinal))) return command;
        // An order isn't a question ("Open Teams?", "Save changes?"), unless it's asked of Dilo: "can you scroll down?".
        if (heard.AsSpan().TrimEnd().EndsWith("?") && !heard.AsSpan(0, heard.Length - said.Length).Contains("you", StringComparison.OrdinalIgnoreCase)) return VoiceCommand.None;
        // "More", "stop", "faster" for a scroll that's going. Another click or key press isn't taken from the room.
        if (again is not null && go is not { Kind: NavKind.Type } && Repeats.Parse(said, again) is not null) return go is { Kind: NavKind.Scroll } ? command : VoiceCommand.None;

        // What changes how Dilo listens has its own plain words: "I'm back" and "take notes" are said to people all day.
        switch (go?.Kind)
        {
            case NavKind.HandsFreeOn or NavKind.StopTyping: return command;
            case NavKind.Wake: return Wake().IsMatch(t) ? command : VoiceCommand.None;
            case NavKind.Sleep: return Sleep().IsMatch(t) ? command : VoiceCommand.None;
            case NavKind.HandsFreeOff: return Off().IsMatch(t) ? command : VoiceCommand.None;
            case NavKind.StartTyping: return StartTyping().IsMatch(t) ? command : VoiceCommand.None;
            // "Type of thing", "type two diabetes", "type it up": the word, not the order.
            case NavKind.Type: return t.StartsWith("type ", StringComparison.Ordinal) && !TypeAsWord().IsMatch(t) ? command : VoiceCommand.None;
        }
        // These change what was just written or done: they only count right after it, when Dilo is being talked to. Cold,
        // nothing of Dilo's is recent enough to mean, and "delete the last paragraph", "undo that" and "cancel that" from
        // a meeting would land on the person's own work.
        if (command.Kind is CommandKind.ClearAll or CommandKind.Rewrite or CommandKind.Mark or CommandKind.ScratchThat or CommandKind.Delete or CommandKind.Undo) return VoiceCommand.None;
        if (!follows && !StartsAStep().IsMatch(t)) return VoiceCommand.None;

        // What was said in its own words (a search, the words to find or to take out) may hold anything.
        var ownText = go is { Kind: NavKind.Search or NavKind.Find };
        // "…and type I'll be there": the words to type are the person's own too.
        if (go?.ThenType is { } typed)
        {
            t = ThenTyped().Replace(t, "");
            // "Go to Google and type in your name" is how to do it, told to a person.
            if (TypeAsWord().IsMatch("type " + Plain(typed))) return VoiceCommand.None;
        }
        if (!ownText && Someone().IsMatch(t)) return VoiceCommand.None;

        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        var harmless = Harmless(command);
        var costly = Costly(command);
        if (!follows)
        {
            if (words == 1 && !harmless) return VoiceCommand.None;
            if (words <= 2 && costly) return VoiceCommand.None;
        }

        // Sure enough in any of the words for it: the Enter key by its name ("hit return"), a place to go by its name.
        var sure = false;
        var pointsAt = Pointing().IsMatch(t);
        switch (command.Kind)
        {
            case CommandKind.Enter:
                // "Press enter", "hit return": the key, by name. "Send it" and a lone "enter" could be about anything.
                if (!PressEnter().IsMatch(t)) return VoiceCommand.None;
                sure = true;
                break;
            case CommandKind.Navigate when go is not null:
                switch (go.Kind)
                {
                    case NavKind.Click or NavKind.DoubleClick or NavKind.RightClick:
                        // A bare "click" lands wherever the pointer happens to be.
                        if (go.Target.Length == 0) { if (!follows) return VoiceCommand.None; }
                        // "Click with her", "click it and see what happens", "click through the slides": not a thing to click.
                        else if (ClickVerb().IsMatch(t)) { if (NotAThing().IsMatch(go.Target)) return VoiceCommand.None; }
                        // "Press release", "pick a card", "hit the road": only what's named like a button.
                        // "Press Send", "hit Reply", "select Yes", "pick Maria" are said to people on every support call.
                        else if (!NameLike(go.Target, said, t, ownWords, thingOnly: true)) return VoiceCommand.None;
                        break;
                    case NavKind.Chat:
                        // "The QoreBit chat", "the general channel": a chat is a thing on a computer.
                        if (!GoVerb().IsMatch(t) || go.Target.Split(' ').Length > 4) return VoiceCommand.None;
                        break;
                    case NavKind.Go:
                        // "Go to", "switch to", "open": "head to Costco" and "visit Grandma" are for people. Then a name to go to.
                        if (go.New is null && !GoVerb().IsMatch(t) || !NameLike(go.Target, said, t, ownWords)) return VoiceCommand.None;
                        // Named, the verb doesn't matter: "start Chrome", "pull up Excel".
                        sure = true;
                        break;
                    case NavKind.Search:
                        // People ask each other to "look up the number" and "google the address" all day, and a search opens
                        // a browser whatever is asked: only "search for …" or one that names the web ("search Google for …").
                        if (!SearchAsked().IsMatch(t) || Pronoun().IsMatch(go.Target)) return VoiceCommand.None;
                        break;
                    case NavKind.Find:
                        // "Find it on the page" is said to a person.
                        if (Pronoun().IsMatch(go.Target)) return VoiceCommand.None;
                        break;
                    case NavKind.Window when go.Of is { Length: > 0 } of && !go.Target.StartsWith("monitor ", StringComparison.Ordinal):
                        // "Close the Henderson account" isn't the window of that name: to close one it has to be called a window.
                        if (!NameLike(of, said, t, ownWords) || go.Target == "close" && !WindowAsked().IsMatch(t)) return VoiceCommand.None;
                        break;
                    case NavKind.Window when go.Target == "close":
                    case NavKind.Keys when go.Target == "close tab":
                        // A room has windows too: "close this window", "close the current tab".
                        if (!ThisOne().IsMatch(t) && !(follows && pointsAt)) return VoiceCommand.None;
                        break;
                }
                break;
        }
        // After "go to Chrome and …", "close it" has something to be about. "…and then hit delete" has not.
        if (follows) return costly && !pointsAt && !ThisOne().IsMatch(t) ? VoiceCommand.None : command;
        var plain = sure || Same(command, Strict(said, ownWords, marksShown, switcher));
        // The looser ways of putting it wait until Dilo is being talked to, unless nothing can be lost by them.
        if (!plain && !harmless) return VoiceCommand.None;
        // "Send it", "copy that", "hide it": about whatever the people talking mean. "Maximize it" can only be the window.
        if (pointsAt && !(plain && harmless)) return VoiceCommand.None;
        // Said as several steps ("…, then …", "… and …"), each of them has to hold too.
        if (!step && CommandSteps.Split(heard) is { Count: > 1 } && CommandSteps.Split(heard, openMic: true, ownWords).Count == 0) return VoiceCommand.None;
        return command;
    }

    /// <summary>Said to Dilo by name: "Dilo, another window", "Hey Dilo, close it".</summary>
    public static bool ByName(string heard) => Named().IsMatch(heard);

    /// <summary>
    /// What was said without "okay", "please" or "can you" in front; null when it's wrapped in words that make it talk
    /// between people: "I want to …", "let's …", "you can …", "yes, …", "no, …".
    /// </summary>
    public static string? Order(string heard)
    {
        var said = Lead().Match(heard) is { Success: true, Length: > 0 } m ? heard[m.Length..] : heard;
        return Phrasing.Bare(said) == said ? said : null;
    }

    /// <summary>Whether a phrase starts like an order: with one of the words a command starts with.</summary>
    public static bool StartsLikeOrder(string said) => StartsAStep().IsMatch(Plain(said));

    /// <summary>The same phrase as the dictation key reads it, where only the plain forms count.</summary>
    private static VoiceCommand Strict(string said, IReadOnlyCollection<string>? ownWords, bool marksShown, bool switcher)
    {
        var plain = Commands.Parse(said, ownWords, marksShown, handsFree: false, switcher: switcher);
        if (plain.Kind != CommandKind.None) return plain;
        var bare = Tail().Replace(said, "");
        return bare.Length < said.Length && bare.Length > 0 ? Commands.Parse(bare, ownWords, marksShown, handsFree: false, switcher: switcher) : plain;
    }

    private static bool Same(VoiceCommand a, VoiceCommand b) =>
        a.Kind == b.Kind && a.Go?.Kind == b.Go?.Kind && a.Go?.Target == b.Go?.Target && a.Go?.Of == b.Go?.Of && a.Go?.New == b.Go?.New;

    /// <summary>Nothing is lost, sent, typed, opened or closed by it, and it's undone in a word: moving the page or the window.</summary>
    private static bool Harmless(VoiceCommand command) => command.Go switch
    {
        { Kind: NavKind.Scroll or NavKind.Hide or NavKind.Wake or NavKind.HandsFreeOn or NavKind.StopTyping } => true,
        { Kind: NavKind.Keys, Target: "zoom in" or "zoom out" or "reset zoom" or "page down" or "page up" or "left" or "right" } => true,
        { Kind: NavKind.Window, Of: null or "", Target: "maximize" or "minimize" or "restore" } => true,
        { Kind: NavKind.Window } w when w.Target.StartsWith("monitor ", StringComparison.Ordinal) => true,
        _ => false,
    };

    /// <summary>It can't be taken back in a word: closing, deleting, cutting, pasting over.</summary>
    private static bool Costly(VoiceCommand command) => command.Kind is CommandKind.Delete or CommandKind.ScratchThat or CommandKind.ClearAll
        || command.Go is { Kind: NavKind.Window, Target: "close" } or { Kind: NavKind.Keys, Target: "close tab" or "cut" or "pasted" }
        || command.Go is { Kind: NavKind.Keys } keys && (keys.Chord.Contains((ushort)0x2E) || keys.Chord.Contains((ushort)0x08)); // Delete, Backspace

    /// <summary>
    /// Whether what's named reads like a thing on a computer: it starts with a name (written with a capital in the middle
    /// of the sentence, or one of the person's own words), or it's "the … window", "my downloads folder", "the pricing page".
    /// </summary>
    private static bool NameLike(string target, string said, string t, IReadOnlyCollection<string>? ownWords, bool thingOnly = false)
    {
        var words = target.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var from = 0;
        while (from < words.Length - 1 && words[from] is "the" or "my" or "a" or "an") from++;
        var count = words.Length - from;
        if (count is 0 or > 6) return false;
        var onAComputer = OnAComputer().IsMatch(words[^1]);
        // "My inbox" is the person's own; "the window" alone could be any window in the room.
        if (onAComputer && (count >= 2 || After(t, " my ", target)))
        {
            for (var i = from; i < words.Length; i++)
            {
                // "Sam's office": somebody's, not something's.
                if (words[i].EndsWith("'s", StringComparison.Ordinal)) return false;
                // "The door and close the window", "the store later", "the file by Friday": more than a thing.
                if (i > from && (words[i] is "and" or "or" or "but" or "then" || WhenOrWhy().IsMatch(words[i]) || Calendar().IsMatch(words[i]))) return false;
            }
            return true;
        }
        if (thingOnly) return false;
        // "The Smith wedding", "the Henderson thing", "the Apollo campaign": with "the", it's the last word that says what
        // it is, and that has to be something on a computer ("the Chrome window", "the Henderson file").
        var the = from > 0 && words[from - 1] is "the" or "a" or "an" || After(t, " the ", target) || After(t, " a ", target) || After(t, " an ", target);
        if (the && !((" " + t + " ").IndexOf(" " + target + " ", StringComparison.Ordinal) is >= 0 and var at
            && t[Math.Min(t.Length, at + target.Length + 1)..].Split(' ', 2)[0] is { Length: > 0 } next && OnAComputer().IsMatch(next))) return false;
        return Whole(words, from, said, ownWords);
    }

    /// <summary>
    /// Whether all of it is a name: every word written with a capital ("Google Maps", "Visual Studio Code") or one of the
    /// person's own words, with at most what it is at the end ("Chrome settings"). "Zoom five minutes early", "Legal with
    /// that", "Chicago next week" and "Grandma on Sunday" start with a name and go on as a sentence.
    /// </summary>
    private static bool Whole(string[] words, int from, string said, IReadOnlyCollection<string>? ownWords)
    {
        var named = 0; // how many words from the start are covered by one of the person's own words
        if (ownWords is not null)
        {
            var rest = string.Join(' ', words, from, words.Length - from);
            foreach (var word in ownWords)
            {
                var o = Plain(word);
                if (o.Length > 1 && (rest == o || rest.StartsWith(o + " ", StringComparison.Ordinal))) named = Math.Max(named, o.Split(' ').Length);
            }
        }
        // "Chrome on the other monitor": where to put it isn't part of its name.
        var end = words.Length;
        if (OnAScreen().IsMatch(words[^1]) && Array.FindIndex(words, from + 1, w => w is "on" or "to" or "onto") is > 0 and var where) end = where;
        for (var i = from; i < end; i++)
        {
            var word = words[i];
            // "Sam's office", "Monday's numbers": somebody's, not something's.
            if (word.EndsWith("'s", StringComparison.Ordinal)) return false;
            if (i - from < named) continue;
            if (i > from && i == end - 1 && OnAComputer().IsMatch(word)) continue;
            // "Monday" and "June" have capitals too, and so has "Dr. Patel".
            if (Calendar().IsMatch(word) || i == from && Title().IsMatch(word) || !IsName(word, said)) return false;
            // "Room Three", "Plan B", "Step Two", "Gate Twelve": a place or a point in something, counted.
            if (i > from && i == end - 1 && Counted().IsMatch(word)) return false;
        }
        return true;
    }

    /// <summary>Whether what was named came right after this word ("go to my inbox": the target is "inbox").</summary>
    private static bool After(string t, string word, string target) =>
        t.EndsWith(word + target, StringComparison.Ordinal) || t.Contains(word + target + " ", StringComparison.Ordinal);

    /// <summary>
    /// Whether the engine wrote this word with a capital somewhere other than at the start of a sentence: that's how it
    /// writes names ("Chrome", "QoreBit"), and how "Open Chrome" differs from "open bar".
    /// </summary>
    private static bool IsName(string word, string said)
    {
        var start = true; // the next word starts a sentence
        var hanging = false; // the word before can't end one ("Go to. Chrome."): the full stop after it was a pause
        for (var i = 0; i < said.Length; i++)
        {
            var c = said[i];
            if (!char.IsLetterOrDigit(c))
            {
                if (c is '.' or '!' or '?' or '…') start = !hanging;
                continue;
            }
            var end = i;
            while (end < said.Length && (char.IsLetterOrDigit(said[end]) || said[end] is '\'' or '’' && end + 1 < said.Length && char.IsLetter(said[end + 1]))) end++;
            if (!start && char.IsUpper(c) && end - i == word.Length && string.Compare(said, i, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0
                && !(c == 'I' && (word.Length == 1 || word[1] is '\''))) return true;
            hanging = !start && said.AsSpan(i, end - i) is "to" or "the" or "a" or "an" or "my" or "on" or "in" or "of" or "for" or "with" or "into" or "onto" or "from";
            start = false;
            i = end - 1;
        }
        return false;
    }

    /// <summary>Lowercase words only, without "please" and "for me" at the end.</summary>
    private static string Plain(string s) => PoliteEnd().Replace(Spaces().Replace(NotWords().Replace(s.ToLowerInvariant().Replace('’', '\''), " "), " ").Trim(), "");

    [GeneratedRegex(@"[^\p{L}\p{N}' ]+")] private static partial Regex NotWords();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"(?<=\S)(?: please| for me| now| right now| thanks| thank you| real quick| if you can| if you could| if you would| would you| will you)+$")] private static partial Regex PoliteEnd();
    // The same words at the end of what was said, capitals and full stop still on it.
    [GeneratedRegex(@"(?<=\S)(?:[\s,]+(?:please|for me|now|right now|thanks|thank you|real quick|if you can|if you could|if you would|would you|will you))+[\s.!?]*$", RegexOptions.IgnoreCase)] private static partial Regex Tail();
    [GeneratedRegex(@"^[^\p{L}\p{N}]*(?:(?:hey|hi|hello|ok|okay|alright|so|um+|uh+|now|then|and|please|yeah|yes|no)[\s,.!]+){0,4}" + Phrasing.Dilo + @"(?![\p{L}\p{N}'’])"
        // "Dilo is listening", "Dilo was great today": about it, not to it.
        + @"(?![\s,]+(?:is|isn't|was|wasn't|has|hasn't|had|does|doesn't|did|didn't|can't|won't|will|would|should|could|might|sounds|seems|looks|keeps|kept|heard|thinks|thought|though|and|or|but)(?![\p{L}\p{N}]))", RegexOptions.IgnoreCase)]
    private static partial Regex Named();
    // What may come before an order from the room. Not "yes", "no", "sure", "wait" or "sorry", which answer somebody.
    [GeneratedRegex(@"^[^\p{L}\p{N}]*(?:(?:hey|ok|okay|alright|all right|so|um+|uh+|uhm|erm?|hmm+|now|then|and|please|kindly|just"
        + @"|(?:can|could|would|will) you(?: (?:please|just|kindly|quickly))*(?: go ahead and)?|go ahead and)(?![\p{L}\p{N}'’])[^\p{L}\p{N}]*)+(?=[\p{L}\p{N}])", RegexOptions.IgnoreCase)]
    private static partial Regex Lead();
    [GeneratedRegex(@"^(?:" + CommandSteps.Verbs + @"|reopen|re open|reset|tab)\b")] private static partial Regex StartsAStep();
    // Somebody else is in it: it's said to a person, or about one.
    [GeneratedRegex(@"\b(?:you|your|yours|yourself|yourselves|him|his|himself|her|hers|herself|them|their|theirs|us|our|ours|me|myself|he|she|they|we|i|everyone|everybody|someone|somebody|anyone|anybody)\b|\b\w+'(?:ll|re|ve|d|m)\b|\b(?:he|she|it|that|there|what|who|where|here|let)'s\b")]
    private static partial Regex Someone();
    // A verb and nothing but "it", "that" or "here": what it's about is known only to the people talking.
    [GeneratedRegex(@"^\w+(?: (?:on|at|up|out|down|off|in|over))? (?:it|that|this|these|those|them|one|here|there|this one|that one|it all|all of it)(?: (?:up|down|out|off|away|back|over|in|on|again|here|there|in here|in there|right here|right there))?$")]
    private static partial Regex Pointing();
    [GeneratedRegex(@"^(?:(?:mon|tues|wednes|thurs|fri|satur|sun)days?|january|february|march|april|may|june|july|august|september|october|november|december)$")] private static partial Regex Calendar();
    // Words that say when, why or for whom: they belong to a sentence, not to a name.
    [GeneratedRegex(@"^(?:next|last|later|tomorrow|today|tonight|yesterday|first|again|soon|only|already|ago|now|here|there|when|if|because|while|until|before|after|by|for|to|in|about|through|at|instead|anyway|though)$")] private static partial Regex WhenOrWhy();
    [GeneratedRegex(@"^(?:it|that|this|them|these|those|here|there|with|through|and|or|then|so)\b")] private static partial Regex NotAThing();
    [GeneratedRegex(@"^(?:dr|mr|mrs|ms|miss|prof|professor|sir|uncle|aunt|auntie|grandma|grandpa|mom|dad)$")] private static partial Regex Title();
    [GeneratedRegex(@"^(?:\p{L}|\d+|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|twenty|thirty)$")] private static partial Regex Counted();
    [GeneratedRegex(@"^(?:it|that|this|them|these|those|him|her|us|me)\b", RegexOptions.IgnoreCase)] private static partial Regex Pronoun();
    [GeneratedRegex(@"^(?:go|switch|open|launch|start|bring up|pull up)\b")] private static partial Regex GoVerb();
    [GeneratedRegex(@"\b(?:window|app|application|program|tab|browser)$")] private static partial Regex WindowAsked();
    [GeneratedRegex(@"^(?:monitor|screen|display)$")] private static partial Regex OnAScreen();
    [GeneratedRegex(@"^(?:press|hit|push|tap) (?:the )?(?:enter|return)(?: key)?$")] private static partial Regex PressEnter();
    [GeneratedRegex(@" (?:and then |and |then |in )?(?:type|write|say) .*$")] private static partial Regex ThenTyped();
    [GeneratedRegex(@"^(?:double click|double tap|right click|left click|single click|click)\b")] private static partial Regex ClickVerb();
    [GeneratedRegex(@"\b(?:this|that|current|active)\b")] private static partial Regex ThisOne();
    [GeneratedRegex(@"\b(?:google|web|internet|online) search\b|^(?:search|look)\b.* (?:on|in|with|using) (?:google|the web|the internet|the net)\b|^search(?: it)?(?: up| for)? (?:google|the web|the internet|the net|online)\b|^search (?:for|up) |^ask google\b| online$")]
    private static partial Regex SearchAsked();
    [GeneratedRegex(@"^wake(?: up| back up)?(?: " + Phrasing.Dilo + @")?$|^(?:start listening again|listen again|resume listening)$|^" + Phrasing.Dilo + "$")] private static partial Regex Wake();
    [GeneratedRegex(@"^(?:go (?:back )?to sleep|sleep mode|pause listening|go on stand ?by)(?: " + Phrasing.Dilo + ")?$")] private static partial Regex Sleep();
    [GeneratedRegex(@"^stop listening$|\bhands? ?free\b")] private static partial Regex Off();
    [GeneratedRegex(@"^(?:start|begin|resume|go to|go into|switch to|enter|turn on|use) (?:typing|dictating|dictation)(?: mode)?$|^(?:typing|dictation) mode(?: on)?$|^(?:typing|dictation) on$")] private static partial Regex StartTyping();
    [GeneratedRegex(@"^type of (?!course\b)|^type (?:[b-hj-z]|one|two|three|four|\d)\b|^type a(?: \S+)?$|^type (?:it|that|this|them|these|those) (?:up|out|in|down|again)\b|^type in (?:the|a|an|my|your|his|her|their|our|this|that)\b|^type (?:your|his|her|their|our)\b"
        + @"|^type (?:faster|slower|quicker|quickly|slowly|harder|louder|softer|quietly|properly|carefully|better|more|less)$|^type (?:the|an|this|that) \S+$")]
    private static partial Regex TypeAsWord();
    // What only a computer has: said last, it makes the rest a name ("the pricing page", "my downloads folder").
    [GeneratedRegex(@"^(?:window|windows|tab|tabs|app|apps|application|program|chat|conversation|channel|thread|page|site|website|web ?page|folder|file|files|document|doc|spreadsheet|browser|settings|preferences|menu|button|link|icon|checkbox|box|field|toolbar|sidebar|taskbar|inbox|email|mail|desktop|terminal|dashboard)$")]
    private static partial Regex OnAComputer();
}
