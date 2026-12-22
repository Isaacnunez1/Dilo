using System.Diagnostics;
using Dilo.Core.Input;
using Dilo.Core.Storage;
using Dilo.Core.Text;
using Keys = Dilo.Core.Input.Keys;

namespace Dilo.Core.Tests;

/// <summary>
/// Bug hunt, round 4: each test says what should happen. A failing test is a confirmed bug (or a phrasing that
/// isn't understood); the passing ones at the end record what was checked and found sound.
/// </summary>
public class Review4Tests
{
    private static string[] Steps(string heard) => CommandSteps.Split(heard).ToArray();
    private static VoiceCommand HandsFree(string heard, bool switcher = false) => Commands.Parse(heard, null, false, handsFree: true, switcher: switcher);
    private static string Found(string? before, string typed, string now) =>
        string.Join("; ", EditLearner.Find(before, typed, now).Select(f => $"{f.Was}>{f.Now}"));

    /// <summary>What Dilo would type for <paramref name="next"/> after the person made this change by hand.</summary>
    private static string AfterLearning(string typed, string now, string next)
    {
        var learned = new List<LearnedFix>();
        foreach (var fix in EditLearner.Find("", typed, now)) Learning.Learn(learned, fix.Was, fix.Now);
        return Learning.Apply(next, learned).Text;
    }

    // ───────────────────────── 1. Ordinary words taken for a command ─────────────────────────

    // CommandSteps.Split: the words to type end like a command, so they're cut short and Enter is pressed.
    // (Commands.BeforeEnter guards "don't/never/to/you … press enter"; Split's own ThenEnter has no guard.)
    [Theory]
    [InlineData("Type don't press enter")]
    [InlineData("Type never hit enter.")]
    [InlineData("Type I'll send it")]
    [InlineData("Go to Slack and type did you send it")]
    [InlineData("Go to Claude and type please don't send the message")]
    [InlineData("Go to Claude and type you need to press enter")]
    public void Words_to_type_that_end_like_send_it_are_typed_whole_and_not_sent(string heard)
    {
        var steps = Steps(heard);
        Assert.DoesNotContain("Press enter", steps);
        Assert.EndsWith(heard.TrimEnd('.')[(heard.LastIndexOf("type ", StringComparison.OrdinalIgnoreCase) + 5)..], steps[^1].TrimEnd('.'));
    }

    // CommandSteps.Tell: "cloud" counts as Claude after any of tell/ask/let/text/message, so plain sentences
    // become a message that is written into the Claude chat and sent.
    [Theory]
    [InlineData("Let cloud storage sync first.")]
    [InlineData("Ask cloud support about the invoice.")]
    [InlineData("Message cloud team about the outage.")]
    [InlineData("Let Claude's reply finish")]
    [InlineData("Let Claude finish first.")]
    [InlineData("Tell Claude to.")]      // a pause after "to": nothing to send yet
    [InlineData("Tell Claude that.")]
    public void A_sentence_that_isnt_a_message_for_Claude_isnt_sent_to_it(string said) => Assert.Null(CommandSteps.Tell(said, "Claude"));

    [Theory]
    [InlineData("Tell Claude Code to run the tests.", "Run the tests.")]
    [InlineData("Tell cloud code to run the tests.", "Run the tests.")]
    public void Claude_Code_is_Claude_too_and_not_part_of_the_message(string said, string message) => Assert.Equal(message, CommandSteps.Tell(said, "Claude"));

    // The lookbehind that lets "…chat type hello" through also cuts ordinary sentences after tab/window/box.
    [Fact]
    public void A_sentence_with_the_word_type_in_it_isnt_a_tab_press_and_typing()
    {
        var steps = Steps("The tab type is wrong.");
        Assert.False(steps.Length > 1 && steps.All(s => HandsFree(s).Kind != CommandKind.None), "Hands-free would press Tab and type: " + string.Join(" | ", steps));
    }

    // While the switcher is open "cancel that" should close it; it removes the last dictation instead.
    [Fact]
    public void Cancel_that_with_the_switcher_open_closes_the_switcher()
    {
        var command = HandsFree("Cancel that.", switcher: true);
        Assert.Equal((CommandKind.Navigate, "switcher cancel"), (command.Kind, command.Go?.Target));
    }

    // A question said in the room opens Alt + Tab (hands-free; mild).
    [Theory]
    [InlineData("What's open?")]
    [InlineData("Use Windows.")]
    [InlineData("Start Windows.")]
    [InlineData("My windows.")]
    public void Ordinary_words_about_windows_dont_open_the_switcher(string said) => Assert.NotEqual("switcher", HandsFree(said).Go?.Target);

    // ───────────────────────── 2. Supported commands that aren't understood ─────────────────────────

    // InSwitcher: SwitcherFiller strips "go " and "one " before the table is looked at, so entries the table
    // itself lists ("one more", "go away", "go to it", "go to that one") can never match; a lead-in isn't dropped.
    [Theory]
    [InlineData("One more.", "switcher next", 1)]
    [InlineData("Go to the next one.", "switcher next", 1)]
    [InlineData("Go to the next window.", "switcher next", 1)]
    [InlineData("Next, next, next.", "switcher next", 3)]
    [InlineData("Okay, next.", "switcher next", 1)]
    [InlineData("Dilo, next.", "switcher next", 1)]
    [InlineData("Go to the previous one.", "switcher back", 1)]
    [InlineData("Go to that one.", "switcher select", 1)]
    [InlineData("Go to it.", "switcher select", 1)]
    [InlineData("Select this window.", "switcher select", 1)]
    [InlineData("Pick this one.", "switcher select", 1)]
    [InlineData("Open this one.", "switcher select", 1)]
    [InlineData("Switch to that one.", "switcher select", 1)]
    [InlineData("Yeah.", "switcher select", 1)]
    [InlineData("Go away.", "switcher cancel", 1)]
    [InlineData("Close the alt tab menu.", "switcher cancel", 1)]
    public void More_ways_to_move_in_the_open_switcher(string said, string does, int times)
    {
        var go = HandsFree(said, switcher: true).Go;
        Assert.Equal((NavKind.Window, does, times), (go?.Kind, go?.Target, go?.Amount));
    }

    [Theory]
    [InlineData("Go to alt tab")]
    [InlineData("Open alt tap")]            // "tab" heard as "tap"
    [InlineData("Open the switcher")]
    [InlineData("Open alt tab manually")]
    [InlineData("Show open apps")]
    [InlineData("What windows are open")]
    [InlineData("Switch apps")]
    public void More_ways_to_ask_for_the_switcher(string said)
    {
        var go = HandsFree(said).Go;
        Assert.Equal((NavKind.Window, "switcher"), (go?.Kind, go?.Target));
    }

    // Said in one breath, hands-free: HandsFree.ActAsync only runs steps when every one is a command *now*, and
    // "Go next" isn't one until the switcher is open; the whole sentence then reads as "open the app 'alt tab and go next'".
    [Theory]
    [InlineData("Open alt tab and go next")]
    [InlineData("Open alt tab. Next. Select.")]
    public void Open_alt_tab_and_go_next_in_one_breath(string said)
    {
        var whole = HandsFree(said).Go;
        Assert.False(whole is { Kind: NavKind.Go }, $"read as: go to “{whole?.Target}”");
        var steps = Steps(said);
        Assert.True(steps.Length > 1);
        Assert.Equal("switcher", HandsFree(steps[0]).Go?.Target);
        Assert.All(steps.Skip(1), s => Assert.NotEqual(CommandKind.None, HandsFree(s).Kind)); // as HandsFree.cs checks them, switcher still closed
    }

    [Theory]
    // A pause in other places than the one that was tested.
    [InlineData("Go to Claude. To the core bit chat. In type. Hello world.", "Go to Claude|Go to the core bit chat|Type Hello world")]
    [InlineData("Go to Claude. To the. Core bit chat.", "Go to Claude|Go to the Core bit chat")]
    // "Say" works in NavigationParser ("go to X and say hello") but not across steps.
    [InlineData("Go to Claude. To the core bit chat. And say hello world.", "Go to Claude|Go to the core bit chat|Type hello world")]
    [InlineData("Go to the core bit chat in the Claude app", "Go to the Claude app|Go to the core bit chat")]
    [InlineData("In the QoreBit chat in Claude type hello world", "Go to Claude|Go to the QoreBit chat|Type hello world")]
    [InlineData("Go to Claude and type hello world and send.", "Go to Claude|Type hello world|Press enter")]
    [InlineData("Go to Claude and type hello world then enter.", "Go to Claude|Type hello world|Press enter")]
    public void More_ways_to_say_several_steps(string heard, string steps) => Assert.Equal(steps.Split('|'), Steps(heard));

    [Fact]
    public void Go_to_Claude_and_find_the_chat_is_two_steps_dilo_knows()
    {
        var steps = Steps("Go to Claude and find the QoreBit chat");
        Assert.Equal(2, steps.Length);
        Assert.All(steps, s => Assert.NotEqual(CommandKind.None, HandsFree(s).Kind));
    }

    [Theory]
    [InlineData("Hey Dilo, tell Claude to run the tests.", "Run the tests.")]
    [InlineData("Okay, tell Claude to run the tests.", "Run the tests.")]
    [InlineData("Dilo. Tell Claude to run the tests.", "Run the tests.")]
    [InlineData("Can you tell Claude to run the tests", "Run the tests")]
    [InlineData("Now tell Claude to run the tests", "Run the tests")]
    [InlineData("Tell Clawd to run the tests", "Run the tests")]
    public void Tell_Claude_with_a_lead_in(string said, string message) => Assert.Equal(message, CommandSteps.Tell(said, "Claude"));

    // ───────────────────────── 3. EditLearner: lessons it should not learn ─────────────────────────

    [Theory]
    [InlineData("The invoice is due in 2024.", "The invoice is due in 2025.")]
    [InlineData("We sold 1500 units.", "We sold 1800 units.")]
    [InlineData("It costs fifteen dollars.", "It costs fifty dollars.")]
    [InlineData("We need thirteen chairs.", "We need thirty chairs.")]
    [InlineData("That is a million dollars.", "That is a billion dollars.")]
    [InlineData("See you on Tuesday then.", "See you on Thursday then.")]
    [InlineData("See you on Monday then.", "See you on Sunday then.")]
    public void A_number_or_a_day_changed_to_another_teaches_nothing(string typed, string now) => Assert.Equal("", Found("", typed, now));

    [Theory]
    [InlineData("Increase the budget.", "Decrease the budget.")]
    [InlineData("The import failed.", "The export failed.")]
    [InlineData("It is a major issue.", "It is a minor issue.")]
    [InlineData("The project is possible.", "The project is impossible.")]
    [InlineData("I am available tomorrow.", "I am unavailable tomorrow.")]
    [InlineData("The login page is broken.", "The logout page is broken.")]
    [InlineData("Please review the contract today.", "Please review the contact today.")]
    [InlineData("The server is up again.", "The service is up again.")]
    [InlineData("Let's meet at the station tonight.", "Let's meet at the stadium tonight.")]
    [InlineData("Ship it to Austin tomorrow.", "Ship it to Boston tomorrow.")]
    [InlineData("We shipped the feature.", "We skipped the feature.")]
    public void A_word_changed_to_a_different_word_teaches_nothing(string typed, string now) => Assert.Equal("", Found("", typed, now));

    [Theory]
    // Grammar and homophones the comment in Worth() says are left to the AI: only caught when the new word is in CommonWords.
    [InlineData("The principal reason is cost.", "The principle reason is cost.")]
    [InlineData("Please advice me on this.", "Please advise me on this.")]
    [InlineData("He ordered desert after dinner.", "He ordered dessert after dinner.")]
    [InlineData("He walked slowly home.", "He walked slower home.")]
    // Style: two everyday words joined. Learning.Learn only refuses a *single* everyday word, so these stick.
    [InlineData("I do not think that works.", "I don't think that works.")]
    [InlineData("I cannot make it tonight.", "I can't make it tonight.")]
    [InlineData("We will see you there.", "We'll see you there.")]
    [InlineData("Hello everyone, welcome back.", "Hello everybody, welcome back.")]
    public void Grammar_and_style_changes_teach_nothing(string typed, string now) => Assert.Equal("", Found("", typed, now));

    [Theory]
    [InlineData("I asked cloud to fix it.", "I asked clo to fix it.")]
    [InlineData("The deployment finished early.", "The deploymen finished early.")]
    public void A_word_caught_half_typed_teaches_nothing(string typed, string now) => Assert.Equal("", Found("", typed, now));

    [Fact]
    public void A_word_written_in_front_isnt_part_of_the_correction() =>
        Assert.Equal("Corbit>QoreBit", Found("", "Corbit is down again this morning.", "So QoreBit is down again this morning."));

    [Theory]
    [InlineData("this is urgent please reply", "this is URGENT please reply")]                    // shouting once
    [InlineData("weekly project update for the team", "Weekly Project Update for the team")]    // a heading
    [InlineData("- milk\n- eggs", "- Milk\n- Eggs")]                                             // a list
    public void Capitals_for_emphasis_or_a_heading_teach_nothing(string typed, string now) => Assert.Equal("", Found("", typed, now));

    // The same, end to end: what one hand edit does to the next dictation.
    [Theory]
    [InlineData("The invoice is due in 2024.", "The invoice is due in 2025.", "The budget for 2024 was approved.")]
    [InlineData("It costs fifteen dollars.", "It costs fifty dollars.", "She turns fifteen in May.")]
    [InlineData("See you on Tuesday then.", "See you on Thursday then.", "The demo is on Tuesday.")]
    [InlineData("Increase the budget.", "Decrease the budget.", "Please increase the font size.")]
    [InlineData("I do not think that works.", "I don't think that works.", "We do not accept returns after thirty days.")]
    [InlineData("Corbit is down again this morning.", "So QoreBit is down again this morning.", "Open Corbit.")]
    public void One_hand_edit_doesnt_rewrite_later_dictations(string typed, string now, string next)
    {
        var after = AfterLearning(typed, now, next);
        Assert.True(after == next || after == "Open QoreBit.", $"“{next}” would now be typed as “{after}”");
    }

    // Learned.cs: a fix that differs only in capitals is a "Keep" (kept as said) and is never put in.
    [Fact]
    public void A_capital_learned_by_hand_is_put_in_next_time()
    {
        Assert.Equal("claude>Claude", Found("", "We use claude for the reviews.", "We use Claude for the reviews."));
        Assert.Equal("Ask Claude about it.", AfterLearning("We use claude for the reviews.", "We use Claude for the reviews.", "Ask claude about it."));
    }

    // …and worse: as a "Keep" it is handed to SoundAlike as a word to leave alone (Polisher.cs:75), so the
    // person's own word "Claude" stops capitalising "claude" from then on.
    [Fact]
    public void A_capital_learned_by_hand_doesnt_switch_off_the_persons_own_word()
    {
        Assert.Equal("Ask Claude about it.", SoundAlike.Apply("Ask claude about it.", ["Claude"]).Text); // before the lesson
        var learned = new List<LearnedFix>();
        foreach (var fix in EditLearner.Find("", "We use claude for the reviews.", "We use Claude for the reviews.")) Learning.Learn(learned, fix.Was, fix.Now);
        var kept = learned.Where(f => f.Keep).Select(f => f.Heard).ToList();
        Assert.Equal("Ask Claude about it.", SoundAlike.Apply(Learning.Apply("Ask claude about it.", learned).Text, ["Claude"], kept).Text);
    }

    // "cloud" is learned as Claude (an existing test asks for it), and then every cloud is a Claude…
    [Fact]
    public void After_cloud_is_learned_as_Claude_the_sky_still_has_clouds() =>
        Assert.Equal("Upload the files to the cloud.", AfterLearning("I asked cloud to fix it.", "I asked Claude to fix it.", "Upload the files to the cloud."));

    // …and putting it back by hand doesn't undo it: "Claude>cloud" is added beside "cloud>Claude" and both run.
    [Fact]
    public void Putting_a_word_back_by_hand_undoes_the_lesson()
    {
        var learned = new List<LearnedFix>();
        foreach (var fix in EditLearner.Find("", "I asked cloud to fix it.", "I asked Claude to fix it.")) Learning.Learn(learned, fix.Was, fix.Now);
        // (An everyday word like "cloud" is no longer swapped everywhere, see LearnedFix.ByContext, so the lesson never
        // shows in Apply; what matters is that putting the word back leaves nothing behind that changes it.)
        foreach (var fix in EditLearner.Find("", "Upload it to the Claude today.", "Upload it to the cloud today.")) Learning.Learn(learned, fix.Was, fix.Now);
        Assert.Equal("Upload it to the cloud today.", Learning.Apply("Upload it to the cloud today.", learned).Text);
    }

    // ───────────────────────── 4. Crashes and slowness ─────────────────────────

    // A settings file edited by hand (DiloSettings.Load allows for that) with an empty side crashes every dictation.
    [Theory]
    [InlineData("cloud", "")]
    [InlineData("", "x")]
    public void An_empty_learned_fix_doesnt_crash_apply(string heard, string use) =>
        Assert.Null(Record.Exception(() => Learning.Apply("Cloud is here, and there.", [new LearnedFix(heard, use)])));

    [Fact]
    public void Split_isnt_slow_on_a_long_run_of_pauses()
    {
        var clock = Stopwatch.StartNew();
        CommandSteps.Split(string.Concat(Enumerable.Repeat(". ", 4000)));
        Assert.True(clock.ElapsedMilliseconds < 1000, $"{clock.ElapsedMilliseconds} ms for 8,000 characters");
    }

    // ───────────────────────── 5. Shortcuts ─────────────────────────

    private static List<(KeyRole, Signal)> Press(ShortcutPair pair, params ushort[] keysDown)
    {
        var seen = new List<(KeyRole, Signal)>();
        foreach (var k in keysDown) { pair.Key(k, true, out var s); seen.AddRange(s); }
        return seen;
    }

    // Dictate Ctrl + Win (default) and send Ctrl + Shift + Win (the second send preset on offer): with Shift
    // pressed first, both start on the same key press. A modifiers-only matcher is only spoiled by a foreign key
    // pressed *after* one of its own.
    [Fact]
    public void A_shortcut_that_holds_another_starts_only_itself_whatever_the_order()
    {
        var pair = new ShortcutPair(new Shortcut(Keys.Ctrl, Keys.Win), new Shortcut(Keys.Alt, Keys.Win), DiloSettings.SendPresets[1]);
        var seen = Press(pair, Keys.LShift, Keys.LCtrl, Keys.LWin);
        Assert.Equal([(KeyRole.Send, Signal.Down)], seen.Where(s => s.Item2 == Signal.Down));
        Assert.False(pair.Dictate.Active && pair.Send!.Active, "dictating and sending at once");
    }

    // Presets that DiloSettings.Clash lets through although one key press starts both: Right Alt (a one-sided key,
    // so a "main" key) is also the Alt of Ctrl + Alt; Right Ctrl likewise.
    [Theory]
    [InlineData(TalkKey.RightAlt, Keys.LCtrl, Keys.RAlt)]
    [InlineData(TalkKey.RightCtrl, Keys.LAlt, Keys.RCtrl)]
    public void Shortcuts_the_settings_allow_never_start_two_things_at_once(TalkKey talk, ushort first, ushort second)
    {
        var settings = new DiloSettings { TalkKey = talk, CommandShortcutKeys = [Keys.Ctrl, Keys.Alt] };
        Assert.Equal("Ctrl + Alt", settings.CommandShortcut.Name); // allowed: Clash sees nothing wrong
        var pair = new ShortcutPair(settings.Shortcut, settings.CommandShortcut, settings.SendShortcut);
        var seen = Press(pair, first, second);
        Assert.True(seen.Count(s => s.Item2 == Signal.Down) <= 1, "started: " + string.Join(", ", seen));
    }

    [Fact]
    public void Send_on_right_alt_and_command_on_ctrl_alt_dont_start_together()
    {
        var settings = new DiloSettings { CommandShortcutKeys = [Keys.Ctrl, Keys.Alt], SendShortcutKeys = [Keys.RAlt] };
        Assert.Equal(("Ctrl + Alt", "Right Alt"), (settings.CommandShortcut.Name, settings.SendShortcut.Name));
        var pair = new ShortcutPair(settings.Shortcut, settings.CommandShortcut, settings.SendShortcut);
        var seen = Press(pair, Keys.LCtrl, Keys.RAlt);
        Assert.True(seen.Count(s => s.Item2 == Signal.Down) <= 1, "started: " + string.Join(", ", seen));
    }

    // ───────────────────────── Checked and found sound (these pass) ─────────────────────────

    [Fact]
    public void The_learner_is_quick_on_a_very_long_box()
    {
        var random = new Random(4);
        var vocabulary = "the build is green and report ready core bit cloud chat type go to open in on with claude press enter send it then now please window tab".Split(' ');
        string Words(int n) => string.Join(" ", Enumerable.Range(0, n).Select(_ => vocabulary[random.Next(vocabulary.Length)]));
        var (typed, page) = (Words(400), Words(20000));
        var clock = Stopwatch.StartNew();
        EditLearner.Find("", typed, page + " " + typed.Replace("cloud", "Claude"));
        EditLearner.Find("", typed, typed + " " + page);
        EditLearner.Find(page, typed, page);
        Assert.True(clock.ElapsedMilliseconds < 2000, $"{clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Odd_input_crashes_nothing()
    {
        string[] odd = ["", " ", "\n", "\t\t", ".", "...", "?!", ",", "'", "’", "—", "\0", "👋", "🙂🙂", "é", "İ", "type", "Type.", "and", "then", "press", "go to", "to the",
            "tell", "Tell Claude", "delete from", "replace with", "next", "0", "999999999999999999999", "next 999999999999999999999 times", "scroll down 99999999999 times",
            "press tab 99999999999999999 times", "press f999999999999", "press plus", "(((", "[a-z]+", "$^", "\\", new string('.', 599), new string('a', 100000), "我今天去商店", "مرحبا كلود"];
        foreach (var o in odd)
        {
            foreach (var handsFree in new[] { false, true })
                foreach (var marks in new[] { false, true })
                    foreach (var switcher in new[] { false, true })
                    {
                        Commands.Parse(o, ["Noctera", ""], marks, handsFree, switcher);
                        if (o.Length < 1000) NavigationParser.Parse(o, marks, handsFree, switcher);
                    }
            CommandSteps.Split(o);
            CommandSteps.Tell(o, "Claude");
            CommandSteps.Tell("Tell " + o + " to go", o);
            EditLearner.Find(o, o, o);
            EditLearner.Find(null, o, null);
            EditLearner.Find("x", "hello there " + o, "hello there " + o + " " + o);
            var learned = new List<LearnedFix>();
            Learning.Learn(learned, o, o);
            Learning.Apply("hello " + o + " there", learned);
        }
    }

    [Theory]
    // The typed text twice in the box, text put before it, more written after it, the text gone: nothing wrong is learned.
    [InlineData("", "Send the report to Corbit today.", "Send the report to Corbit today. Send the report to QoreBit today.", "")]
    [InlineData("", "Send the report to Corbit today.", "Note for later. Send the report to QoreBit today.", "Corbit>QoreBit")]
    [InlineData("", "Send the report to Corbit", "Send the report to QoreBit please and thanks", "Corbit>QoreBit")]
    [InlineData("", "Send the report to Corbit", "Send the report to", "")]
    [InlineData("", "Hello 👋 cloud how are you", "Hello 👋 Claude how are you", "cloud>Claude")]
    [InlineData("", "Привет клауд как дела сегодня", "Привет Клод как дела сегодня", "клауд>Клод")]
    [InlineData("", "我今天去商店买东西", "我明天去商店买东西", "")]
    [InlineData("", "the the the the the", "the the the the the", "")]
    [InlineData("", "...", "...", "")]
    public void The_learner_copes_with_where_the_text_stands(string before, string typed, string now, string learned) => Assert.Equal(learned, Found(before, typed, now));

    [Theory]
    // Said with the switcher open but not about it: nothing moves.
    [InlineData("Next week works for me.")]
    [InlineData("Yes, I'll be there at five.")]
    [InlineData("Right, so the next thing is the budget.")]
    [InlineData("There are two more.")]
    [InlineData("Back in five.")]
    public void A_sentence_with_the_switcher_open_moves_nothing(string said) => Assert.Equal(CommandKind.None, HandsFree(said, switcher: true).Kind);
}
