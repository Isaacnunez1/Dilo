using Dilo.Core.Input;
using Dilo.Core.Storage;
using Dilo.Core.Text;
using Keys = Dilo.Core.Input.Keys;

namespace Dilo.Core.Tests;

/// <summary>What's said with the command key: every step of it, in order.</summary>
public class CommandStepsTests
{
    private static string[] Steps(string heard) => CommandSteps.Split(heard).ToArray();

    [Theory]
    // As the engine wrote it for the person who asked for this.
    [InlineData("Go to Claude. To the core bit chat In type Hello World", "Go to Claude|Go to the core bit chat|Type Hello World")]
    [InlineData("Go to Claude, to the QoreBit chat and type hello world", "Go to Claude|Go to the QoreBit chat|Type hello world")]
    // Hands-free joins what was said either side of a pause: the full stop in the middle means nothing.
    [InlineData("Go to Chrome and. Open a new tab.", "Go to Chrome|Open a new tab")]
    [InlineData("Go to. Chrome.", "Go to Chrome")]
    [InlineData("Open a new. Claude window.", "Open a new Claude window")]
    [InlineData("Go to the. Dilo app chat.", "Go to the Dilo app chat")]
    [InlineData("Go to Claude to the core bit chat and type hello world", "Go to Claude|Go to the core bit chat|Type hello world")]
    [InlineData("Go to Claude to the core bit chat type hello world", "Go to Claude|Go to the core bit chat|Type hello world")]
    [InlineData("Go to the QoreBit chat in Claude and type hello world", "Go to Claude|Go to the QoreBit chat|Type hello world")]
    [InlineData("In Claude, open the QoreBit chat and type hello world", "Go to Claude|Open the QoreBit chat|Type hello world")]
    [InlineData("Open Claude, go to the QoreBit chat, type hello world and press enter", "Open Claude|Go to the QoreBit chat|Type hello world|Press enter")]
    [InlineData("Go to the chat with Sam in Slack and type running late and send it", "Go to Slack|Go to the chat with Sam|Type running late|Press enter")]
    [InlineData("Go to Chrome, open a new tab and search for blue shoes", "Go to Chrome|Open a new tab|Search for blue shoes")]
    [InlineData("Dilo, can you go to Slack and open the general channel please", "Go to Slack|Open the general channel")]
    [InlineData("Switch to Chrome then click the contact us link", "Switch to Chrome|Click the contact us link")]
    [InlineData("Click reply and type hello press enter", "Click reply|Type hello|Press enter")]
    public void A_request_is_its_steps_in_order(string heard, string steps) => Assert.Equal(steps.Split('|'), Steps(heard));

    [Theory]
    [InlineData("Click Terms and Conditions")]
    [InlineData("Open a new Claude window")]
    [InlineData("Delete everything from Monday to Friday")]
    [InlineData("Scroll down")]
    [InlineData("Make it more formal")]
    [InlineData("Press enter")]
    public void One_thing_stays_one_step(string heard) => Assert.Equal([heard], Steps(heard));

    [Fact]
    public void What_is_typed_stays_in_one_piece() =>
        Assert.Equal(["Type I went to the store, and then I bought milk and eggs."], Steps("Type I went to the store, and then I bought milk and eggs."));

    [Fact]
    public void Every_step_is_a_command_dilo_knows()
    {
        foreach (var step in Steps("Go to Claude. To the core bit chat In type Hello World"))
            Assert.NotEqual(CommandKind.None, Commands.Parse(step, null, false, handsFree: true).Kind);
        var chat = Commands.Parse("Go to the core bit chat", null, false, handsFree: true).Go!;
        Assert.Equal(NavKind.Chat, chat.Kind);
        Assert.Equal("core bit", chat.Target);
    }

    [Fact]
    public void A_misheard_name_still_finds_its_chat()
    {
        // In the list of chats: one that sounds like it.
        var found = NameMatch.Find("core bit", [new Named("New chat", "button"), new Named("QoreBit", "link"), new Named("Trading platform", "link")]);
        Assert.Equal([1], found.Indexes);
        // Also as the start of a longer title, and next to others that don't sound like it.
        var titled = NameMatch.Find("core bit", [new Named("Trading platform ideas", "link"), new Named("QoreBit pricing page", "link"), new Named("Core values draft", "link")]);
        Assert.Contains(1, titled.Indexes);
        Assert.Equal([1], NameMatch.Find("QoreBit", [new Named("Trading platform ideas", "link"), new Named("QoreBit pricing page", "link")]).Indexes);
        // And a name in Your words is put right before anything is looked for.
        Assert.Equal("Go to the QoreBit chat", SoundAlike.Apply("Go to the core bit chat", ["QoreBit"]).Text);
    }

    [Fact]
    public void The_dictation_key_and_the_command_key_are_told_apart()
    {
        var pair = new ShortcutPair(new Shortcut(Keys.Ctrl, Keys.Win), new Shortcut(Keys.Alt, Keys.Win));
        var seen = new List<(KeyRole, Signal)>();
        void Press(ushort vk, bool down) { pair.Key(vk, down, out var s); seen.AddRange(s); }

        Press(Keys.LCtrl, true); Press(Keys.LWin, true);
        Assert.Equal([(KeyRole.Dictate, Signal.Down)], seen);
        Press(Keys.LWin, false); Press(Keys.LCtrl, false);
        Assert.Equal((KeyRole.Dictate, Signal.Up), seen[^1]);

        seen.Clear();
        Press(Keys.LAlt, true); Press(Keys.LWin, true);
        Assert.Equal([(KeyRole.Command, Signal.Down)], seen);
        Press(Keys.LAlt, false); Press(Keys.LWin, false);
        Assert.Equal([(KeyRole.Command, Signal.Down), (KeyRole.Command, Signal.Up)], seen);

        // Win first works for both.
        seen.Clear();
        Press(Keys.LWin, true); Press(Keys.LAlt, true); Press(Keys.LWin, false); Press(Keys.LAlt, false);
        Assert.Equal([(KeyRole.Command, Signal.Down), (KeyRole.Command, Signal.Up)], seen);
    }

    [Fact]
    public void Moving_from_one_key_to_the_other_ends_the_first_before_the_second_starts()
    {
        var pair = new ShortcutPair(new Shortcut(Keys.Ctrl, Keys.Win), new Shortcut(Keys.Ctrl, Keys.Alt, Keys.Win));
        var seen = new List<(KeyRole, Signal)>();
        void Press(ushort vk, bool down) { pair.Key(vk, down, out var s); seen.AddRange(s); }
        Press(Keys.LCtrl, true); Press(Keys.LWin, true); Press(Keys.LAlt, true);
        Assert.Equal([(KeyRole.Dictate, Signal.Down), (KeyRole.Dictate, Signal.Spoiled), (KeyRole.Command, Signal.Down)], seen);
    }

    [Fact]
    public void The_command_key_is_never_the_dictation_key()
    {
        var s = new DiloSettings();
        Assert.Equal("Ctrl + Win", s.Shortcut.Name);
        Assert.Equal("Alt + Win", s.CommandShortcut.Name);
        // The person's own dictation shortcut takes Alt + Win: the command key moves.
        s.TalkKey = TalkKey.Custom;
        s.CustomShortcut = [Keys.Alt, Keys.Win];
        Assert.Equal("Ctrl + Alt", s.CommandShortcut.Name);
        Assert.NotNull(DiloSettings.Clash(new Shortcut((ushort)(Keys.F1 + 8)), new Shortcut(Keys.Ctrl, (ushort)(Keys.F1 + 8))));
        Assert.Null(DiloSettings.Clash(new Shortcut(Keys.Ctrl, Keys.Win), new Shortcut(Keys.Alt, Keys.Win)));
    }

    [Theory]
    [InlineData("Open alt tab.")]
    [InlineData("Open the Alt-Tab menu.")]
    [InlineData("Alt tab")]
    [InlineData("Show windows.")]
    [InlineData("Show me all my open windows")]
    [InlineData("Window switcher")]
    public void The_window_switcher_is_asked_for_in_many_ways(string said)
    {
        var go = Commands.Parse(said, null, false, handsFree: true).Go;
        Assert.Equal((NavKind.Window, "switcher"), (go?.Kind, go?.Target));
    }

    [Theory]
    [InlineData("Next.", "switcher next", 1)]
    [InlineData("Go next.", "switcher next", 1)]
    [InlineData("Go forward.", "switcher next", 1)]
    [InlineData("Go backward.", "switcher back", 1)]
    [InlineData("Go back.", "switcher back", 1)]
    [InlineData("Next three times.", "switcher next", 3)]
    [InlineData("Back two", "switcher back", 2)]
    [InlineData("Select.", "switcher select", 1)]
    [InlineData("That one.", "switcher select", 1)]
    [InlineData("Enter.", "switcher select", 1)]
    [InlineData("Cancel.", "switcher cancel", 1)]
    public void With_the_switcher_open_short_words_move_in_it(string said, string does, int times)
    {
        var go = Commands.Parse(said, null, false, handsFree: true, switcher: true).Go;
        Assert.Equal((NavKind.Window, does, times), (go?.Kind, go?.Target, go?.Amount));
    }

    [Theory]
    [InlineData("Next.")]
    [InlineData("Select.")]
    [InlineData("That one.")]
    [InlineData("Open a window")]
    [InlineData("Close the window")]
    public void Without_the_switcher_those_words_dont_touch_it(string said)
    {
        var go = Commands.Parse(said, null, false, handsFree: true).Go;
        Assert.False(go is { Kind: NavKind.Window } && go.Target.StartsWith("switcher"));
    }

    [Fact]
    public void Other_commands_still_work_while_the_switcher_is_open()
    {
        Assert.Equal(NavKind.Go, Commands.Parse("Go to Chrome", null, false, handsFree: true, switcher: true).Go?.Kind);
        Assert.Equal("alt tab", Commands.Parse("Press alt tab", null, false, handsFree: true).Go?.Target);
    }

    [Theory]
    [InlineData("Tell Claude to fix the header on the pricing page.", "Fix the header on the pricing page.")]
    [InlineData("Ask cloud what the status of the build is", "What the status of the build is")]
    [InlineData("Tell clot that the build failed, and then check the logs.", "The build failed, and then check the logs.")]
    [InlineData("Dilo, tell Claude: run the tests again", "Run the tests again")]
    [InlineData("Message Claude, go to the settings page and click save", "Go to the settings page and click save")]
    public void Tell_Claude_gives_the_message_whole(string said, string message) => Assert.Equal(message, CommandSteps.Tell(said, "Claude"));

    [Theory]
    [InlineData("Go to Claude")]
    [InlineData("Tell me a joke")]
    [InlineData("Open Claude and type hello")]
    [InlineData("Tell Claude")]
    public void What_isnt_a_message_for_the_chat_is_left_alone(string said) => Assert.Null(CommandSteps.Tell(said, "Claude"));

    [Fact]
    public void Tell_works_for_whichever_app_was_chosen()
    {
        Assert.Equal("Ship it", CommandSteps.Tell("Tell Cursor to ship it", "Cursor"));
        Assert.Null(CommandSteps.Tell("Tell Claude to ship it", "Cursor"));
    }

    [Fact]
    public void The_send_key_has_keys_of_its_own()
    {
        var settings = new Dilo.Core.Storage.DiloSettings();
        Assert.Equal("Shift + Win", settings.SendShortcut.Name);
        // Taken by the command key: it moves to the next one that's free.
        settings.CommandShortcutKeys = settings.SendShortcut.Keys.ToArray();
        Assert.Null(Dilo.Core.Storage.DiloSettings.Clash(settings.CommandShortcut, settings.SendShortcut));
        Assert.Null(Dilo.Core.Storage.DiloSettings.Clash(settings.Shortcut, settings.SendShortcut));
    }

    [Fact]
    public void Three_shortcuts_each_raise_their_own_role()
    {
        var keys = new Dilo.Core.Input.ShortcutPair(new(Dilo.Core.Input.Keys.Ctrl, Dilo.Core.Input.Keys.Win), new(Dilo.Core.Input.Keys.Alt, Dilo.Core.Input.Keys.Win), new(Dilo.Core.Input.Keys.Shift, Dilo.Core.Input.Keys.Win));
        keys.Key(Dilo.Core.Input.Keys.LShift, true, out _);
        keys.Key(Dilo.Core.Input.Keys.LWin, true, out var down);
        Assert.Equal([(Dilo.Core.Input.KeyRole.Send, Dilo.Core.Input.Signal.Down)], down);
        keys.Key(Dilo.Core.Input.Keys.LWin, false, out var up);
        Assert.Contains((Dilo.Core.Input.KeyRole.Send, Dilo.Core.Input.Signal.Up), up);
    }
}

public class RepeatsTests
{
    private static VoiceCommand Do(string said, VoiceCommand? again = null) => Commands.Parse(said, null, false, handsFree: true, switcher: false, again: again);

    [Theory]
    [InlineData("More.")]
    [InlineData("more")]
    [InlineData("Again.")]
    [InlineData("Some more.")]
    [InlineData("Do that again.")]
    [InlineData("One more time.")]
    [InlineData("And again")]
    [InlineData("More, please.")]
    public void More_after_a_scroll_scrolls_the_same_way_again(string said)
    {
        var first = Do("Scroll up.");
        Assert.Equal(NavKind.Scroll, first.Go!.Kind);
        var more = Do(said, first);
        Assert.Equal(CommandKind.Navigate, more.Kind);
        Assert.Equal(NavKind.Scroll, more.Go!.Kind);
        Assert.Equal("up", more.Go.Target);
        Assert.Equal(first.Go.Amount, more.Go.Amount);
        Assert.Equal(0, more.Go.Pace);
    }

    [Fact]
    public void More_means_nothing_without_a_command_before_it()
    {
        Assert.Equal(CommandKind.None, Do("More.").Kind);
        Assert.Equal(CommandKind.None, Do("Again.").Kind);
        // And nothing after a command that shouldn't be done twice.
        Assert.Equal(CommandKind.None, Do("More.", Do("Go to Chrome.")).Kind);
        Assert.Equal(CommandKind.None, Do("Again.", Do("Delete the last sentence.")).Kind);
        Assert.Equal(CommandKind.None, Do("Again.", Do("Press enter.")).Kind);
    }

    [Fact]
    public void Amounts_and_directions()
    {
        var first = Do("Scroll down.");
        Assert.Equal(first.Go!.Amount * 2, Do("Two more times.", first).Go!.Amount);
        Assert.Equal(first.Go.Amount * 3, Do("A lot more.", first).Go!.Amount);
        Assert.True(Do("A little more.", first).Go!.Amount < first.Go.Amount);
        Assert.Equal("up", Do("The other way.", first).Go!.Target);
        Assert.Equal("up", Do("Too far.", first).Go!.Target);
        Assert.Equal("up", Do("Up more.", first).Go!.Target);
        Assert.Equal("down", Do("More down.", first).Go!.Target);
        // Ordinary talk isn't a repeat.
        Assert.Equal(CommandKind.None, Do("More than I expected.", first).Kind);
        Assert.Equal(CommandKind.None, Do("I need more time for this.", first).Kind);
    }

    [Fact]
    public void Keys_can_be_pressed_again()
    {
        var tab = Do("Press page down.");
        Assert.Equal(NavKind.Keys, tab.Go!.Kind);
        var again = Do("Again.", tab);
        Assert.Equal(NavKind.Keys, again.Go!.Kind);
        Assert.Equal(tab.Go.Chord, again.Go.Chord);
    }

    [Theory]
    [InlineData("Keep scrolling down.", "down", 2)]
    [InlineData("Keep scrolling.", "down", 2)]
    [InlineData("Start scrolling up.", "up", 2)]
    [InlineData("Scroll down slowly.", "down", 1)]
    [InlineData("Scroll up continuously.", "up", 2)]
    [InlineData("Scroll down until I say stop.", "down", 2)]
    [InlineData("Keep scrolling down fast.", "down", 3)]
    [InlineData("Auto scroll.", "down", 2)]
    public void A_scroll_that_keeps_going(string said, string direction, int pace)
    {
        var go = Do(said).Go!;
        Assert.Equal(NavKind.Scroll, go.Kind);
        Assert.Equal(direction, go.Target);
        Assert.Equal(pace, go.Pace);
    }

    [Fact]
    public void Keep_going_after_a_scroll_scrolls_on_and_stop_stops_it()
    {
        var first = Do("Scroll up.");
        var on = Do("Keep going.", first);
        Assert.Equal("up", on.Go!.Target);
        Assert.Equal(2, on.Go.Pace);
        Assert.Equal("stop", Do("Stop.", on).Go!.Target);
        Assert.Equal("stop", Do("That's enough.", on).Go!.Target);
        Assert.Equal(3, Do("Faster.", on).Go!.Pace);
        Assert.Equal(1, Do("Slower.", on).Go!.Pace);
        Assert.Equal("down", Do("The other way.", on).Go!.Target);
        Assert.Equal(2, Do("The other way.", on).Go!.Pace);
        // "Stop" is only a command while something is scrolling on.
        Assert.Equal(CommandKind.None, Do("Stop.", first).Kind);
        Assert.Equal(CommandKind.None, Do("Faster.", first).Kind);
    }

    [Fact]
    public void All_the_way_up_is_the_top()
    {
        Assert.Equal("top", Do("Scroll all the way up.").Go!.Target);
        Assert.Equal("bottom", Do("Scroll all the way down.").Go!.Target);
        Assert.Equal("top", Do("Scroll to the top.").Go!.Target);
    }
}

public class MouseShortcutTests
{
    [Fact]
    public void A_mouse_button_is_a_shortcut_like_any_key()
    {
        var middle = new Shortcut(Keys.MouseMiddle);
        Assert.Null(middle.Problem);
        Assert.Equal("Middle click", middle.Name);
        Assert.Equal("Ctrl + Mouse back button", new Shortcut(Keys.Ctrl, Keys.MouseBack).Name);
        var pair = new ShortcutPair(new Shortcut(Keys.Ctrl, Keys.Win), new Shortcut(Keys.MouseMiddle), new Shortcut(Keys.Shift, Keys.Win));
        Assert.True(pair.UsesMouse);
        Assert.True(pair.Ready(Keys.MouseMiddle));
        Assert.False(pair.Ready(Keys.MouseBack));
        pair.Key(Keys.MouseMiddle, true, out var down);
        Assert.Contains((KeyRole.Command, Signal.Down), down);
        Assert.False(pair.Ready(Keys.MouseMiddle));
        pair.Key(Keys.MouseMiddle, false, out var up);
        Assert.Contains((KeyRole.Command, Signal.Up), up);
        Assert.False(new ShortcutPair(new Shortcut(Keys.Ctrl, Keys.Win), new Shortcut(Keys.Alt, Keys.Win)).UsesMouse);
    }

    [Fact]
    public void With_ctrl_the_button_only_counts_while_ctrl_is_held()
    {
        var pair = new ShortcutPair(new Shortcut(Keys.Ctrl, Keys.MouseMiddle), new Shortcut(Keys.Alt, Keys.Win));
        Assert.False(pair.Ready(Keys.MouseMiddle));
        pair.Key(Keys.LCtrl, true, out _);
        Assert.True(pair.Ready(Keys.MouseMiddle));
    }

    [Fact]
    public void Two_shortcuts_cannot_both_be_the_middle_button()
    {
        var s = new DiloSettings { CommandShortcutKeys = [Keys.MouseMiddle], SendShortcutKeys = [Keys.MouseMiddle] };
        Assert.Equal("Middle click", s.CommandShortcut.Name);
        Assert.NotEqual("Middle click", s.SendShortcut.Name);
    }
}

public class CountedLineBreakTests
{
    [Theory]
    [InlineData("Next two lines.", "\n\n")]
    [InlineData("Next three lines.", "\n\n\n")]
    [InlineData("next four lines", "\n\n\n\n")]
    [InlineData("New 3 lines.", "\n\n\n")]
    [InlineData("Next to lines.", "\n\n")]
    [InlineData("Two new lines.", "\n\n")]
    [InlineData("New line twice.", "\n\n")]
    [InlineData("Next line three times.", "\n\n\n")]
    [InlineData("Skip a line.", "\n\n")]
    [InlineData("Skip two lines.", "\n\n\n")]
    [InlineData("Blank line.", "\n\n")]
    [InlineData("Next line.", "\n")]
    [InlineData("New line.", "\n")]
    [InlineData("New paragraph.", "\n\n")]
    public void Said_alone(string said, string typed) => Assert.Equal(typed, Commands.LineBreaks(said));

    [Theory]
    [InlineData("That's the first thought. Next two lines. And here is the second.", "That's the first thought.\n\nAnd here is the second.")]
    [InlineData("First idea. Next three lines. Second idea.", "First idea.\n\n\nSecond idea.")]
    [InlineData("First idea. Skip a line. Second idea.", "First idea.\n\nSecond idea.")]
    [InlineData("One thing. New line. another thing.", "One thing.\nAnother thing.")]
    public void Said_between_sentences(string said, string typed) => Assert.Equal(typed, Commands.LineBreaks(said));

    [Theory]
    [InlineData("The next two lines are the important ones.")]
    [InlineData("If you skip a line the form breaks.")]
    [InlineData("Read the next three lines of the poem.")]
    public void Talk_about_lines_stays_as_it_is(string said) => Assert.Equal(said, Commands.LineBreaks(said));
}

public class OneShortcutAtATimeTests
{
    private static List<(KeyRole, Signal)> Press(ShortcutPair pair, params (ushort Vk, bool Down, long At)[] keys)
    {
        var seen = new List<(KeyRole, Signal)>();
        foreach (var (vk, down, at) in keys) { pair.Key(vk, down, out var s, at); seen.AddRange(s); }
        return seen;
    }

    [Fact]
    public void One_press_that_completes_two_shortcuts_starts_the_one_with_more_keys()
    {
        var pair = new ShortcutPair(new Shortcut(Keys.Ctrl, Keys.Win), new Shortcut(Keys.Alt, Keys.Win), new Shortcut(Keys.Ctrl, Keys.Shift, Keys.Win));
        var seen = Press(pair, (Keys.LShift, true, 0), (Keys.LCtrl, true, 30), (Keys.LWin, true, 60));
        Assert.Equal([(KeyRole.Send, Signal.Down)], seen);
        // Letting go ends that one only.
        seen = Press(pair, (Keys.LWin, false, 2000), (Keys.LCtrl, false, 2010), (Keys.LShift, false, 2020));
        Assert.Equal([(KeyRole.Send, Signal.Up)], seen);
    }

    [Fact]
    public void A_key_that_slips_in_while_dictating_doesnt_start_another_shortcut()
    {
        var pair = new ShortcutPair(new Shortcut(Keys.Ctrl, Keys.Win), new Shortcut(Keys.Alt, Keys.Win), new Shortcut(Keys.Ctrl, Keys.Shift, Keys.Win));
        var seen = Press(pair, (Keys.LCtrl, true, 0), (Keys.LWin, true, 40), (Keys.LShift, true, 3000));
        Assert.DoesNotContain((KeyRole.Send, Signal.Down), seen);
        // Everything let go, the send key works as ever.
        Press(pair, (Keys.LShift, false, 3100), (Keys.LWin, false, 3110), (Keys.LCtrl, false, 3120));
        seen = Press(pair, (Keys.LCtrl, true, 5000), (Keys.LShift, true, 5030), (Keys.LWin, true, 5060));
        Assert.Equal([(KeyRole.Send, Signal.Down)], seen);
    }

    [Fact]
    public void Right_alt_with_ctrl_alt_starts_one_of_them()
    {
        var pair = new ShortcutPair(new Shortcut(Keys.RAlt), new Shortcut(Keys.Ctrl, Keys.Alt));
        var seen = Press(pair, (Keys.LCtrl, true, 0), (Keys.RAlt, true, 20));
        Assert.Single(seen.Where(s => s.Item2 == Signal.Down));
        Assert.Equal((KeyRole.Command, Signal.Down), seen.Single(s => s.Item2 == Signal.Down));
    }
}

public class LearningWithADictionaryTests
{
    [Fact]
    public void An_everyday_word_is_only_changed_where_it_fits()
    {
        var learned = new List<LearnedFix>();
        Learning.Learn(learned, "cloud", "Claude");
        Assert.True(learned[0].ByContext);
        Assert.Equal("Upload it to the cloud.", Learning.Apply("Upload it to the cloud.", learned).Text);
        Assert.Contains("cloud -> Claude", Dilo.Core.Ai.AiPrompt.Message(new Dilo.Core.Ai.FixRequest("hi", [], Learned: learned)));
        // A word no dictionary has is changed every time; so is a name spelled another way, and a capital.
        Learning.Learn(learned, "Corbit", "QoreBit");
        Learning.Learn(learned, "Anna", "Ana");
        Learning.Learn(learned, "claude", "Claude");
        Assert.Equal("Ask Ana if QoreBit and Claude are up.", Learning.Apply("Ask Anna if Corbit and claude are up.", learned).Text);
    }

    [Fact]
    public void Changing_it_back_takes_the_lesson_away()
    {
        var learned = new List<LearnedFix>();
        Learning.Learn(learned, "Corbit", "QoreBit");
        Learning.Learn(learned, "QoreBit", "Corbit");
        Assert.Empty(learned);
    }

    [Theory]
    [InlineData("We ship in 2024.", "We ship in 2025.")]
    [InlineData("Please increase the font size.", "Please decrease the font size.")]
    [InlineData("I do not agree.", "I don't agree.")]
    [InlineData("Meet me on Tuesday then.", "Meet me on Thursday then.")]
    [InlineData("This is urgent, please.", "This is URGENT, please.")]
    [InlineData("The deployment went fine.", "The deploymen went fine.")]
    public void A_change_of_mind_teaches_nothing(string typed, string now) => Assert.Empty(EditLearner.Find("", typed, now));

    [Fact]
    public void A_word_the_cursor_is_still_in_isnt_finished()
    {
        var now = "Go to the QoreB chat now.";
        Assert.Empty(EditLearner.Find("", "Go to the core bit chat now.", now, caret: now.IndexOf("QoreB", StringComparison.Ordinal) + 5));
        now = "Go to the QoreBit chat now.";
        Assert.Equal([new HandFix("core bit", "QoreBit")], EditLearner.Find("", "Go to the core bit chat now.", now, caret: now.Length));
    }

    [Fact]
    public void Words_added_beside_the_correction_arent_part_of_it()
    {
        Assert.Equal([new HandFix("Corbit", "QoreBit")], EditLearner.Find("", "Corbit is down again this morning.", "So QoreBit is down again this morning."));
    }
}
