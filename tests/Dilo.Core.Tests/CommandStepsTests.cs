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
