using Dilo.Core.Input;

namespace Dilo.Core.Tests;

/// <summary>Keys that aren't Dilo's: another modifier held as well, and modifiers Dilo only thinks are held.</summary>
public class KeyStateTests
{
    private const ushort Tab = 0x09, F9 = 0x78, A = 0x41;

    private static ShortcutPair Pair(Shortcut command) => new(new Shortcut(Keys.Ctrl, Keys.Win), command);

    private static (Verdict Verdict, string Signals) Key(ShortcutPair pair, ushort vk, bool down)
    {
        var verdict = pair.Key(vk, down, out var signals);
        return (verdict, string.Join(",", signals.Select(s => $"{s.Role}:{s.Signal}")));
    }

    [Fact]
    public void Ctrl_Shift_Tab_is_not_Ctrl_Tab()
    {
        var pair = Pair(new Shortcut(Keys.Ctrl, Tab));
        Key(pair, Keys.LCtrl, true);
        Key(pair, Keys.LShift, true);
        Assert.Equal((Verdict.Pass, ""), Key(pair, Tab, true));
        Assert.Equal((Verdict.Pass, ""), Key(pair, Tab, false));
        // Shift let go: Ctrl + Tab is Dilo's again.
        Key(pair, Keys.LShift, false);
        Assert.Equal((Verdict.Swallow, "Command:Down"), Key(pair, Tab, true));
    }

    [Theory]
    [InlineData(Keys.LShift)]
    [InlineData(Keys.RCtrl)]
    [InlineData(Keys.LAlt)]
    [InlineData(Keys.LWin)]
    public void A_modifier_with_a_single_key_shortcut_leaves_it_to_the_app(ushort modifier)
    {
        var pair = Pair(new Shortcut(F9));
        Key(pair, modifier, true);
        Assert.Equal((Verdict.Pass, ""), Key(pair, F9, true));
        Key(pair, F9, false);
        Key(pair, modifier, false);
        Assert.Equal((Verdict.Swallow, "Command:Down"), Key(pair, F9, true));
    }

    [Fact]
    public void A_mouse_button_with_Ctrl_held_is_an_ordinary_click()
    {
        var pair = Pair(new Shortcut(Keys.MouseMiddle));
        Assert.True(pair.Ready(Keys.MouseMiddle));
        Key(pair, Keys.LCtrl, true);
        Assert.False(pair.Ready(Keys.MouseMiddle));
        Key(pair, Keys.LCtrl, false);
        Assert.True(pair.Ready(Keys.MouseMiddle));
    }

    [Fact]
    public void A_right_hand_key_as_the_shortcut_is_not_its_own_extra()
    {
        var pair = Pair(new Shortcut(Keys.RAlt));
        Assert.Equal((Verdict.Swallow, "Command:Down"), Key(pair, Keys.RAlt, true));
        Assert.Equal("Command:Up", Key(pair, Keys.RAlt, false).Signals);
    }

    [Fact]
    public void The_shortcut_with_more_keys_still_wins()
    {
        var pair = new ShortcutPair(new Shortcut(Keys.Ctrl, Tab), new Shortcut(Keys.Ctrl, Keys.Shift, Tab));
        Key(pair, Keys.LCtrl, true);
        Key(pair, Keys.LShift, true);
        Assert.Equal((Verdict.Swallow, "Command:Down"), Key(pair, Tab, true));
    }

    [Fact]
    public void A_Ctrl_let_go_where_Dilo_couldnt_see_doesnt_turn_Tab_into_the_command_key()
    {
        var down = new HashSet<ushort>();
        var pair = Pair(new Shortcut(Keys.Ctrl, Tab));
        pair.IsDown = down.Contains;
        // Ctrl + Shift + Esc: Task Manager (an administrator's window) comes up, and the keys are let go over it, unseen.
        down.Add(Keys.LCtrl);
        Key(pair, Keys.LCtrl, true);
        down.Clear();
        // Back in a document: Tab is Tab.
        Assert.Equal((Verdict.Pass, ""), Key(pair, Tab, true));
        Key(pair, Tab, false);
        // And really held, it's the command key.
        down.Add(Keys.LCtrl);
        Key(pair, Keys.LCtrl, true);
        Assert.Equal((Verdict.Swallow, "Command:Down"), Key(pair, Tab, true));
    }

    [Fact]
    public void A_stale_Ctrl_doesnt_make_Win_alone_start_a_dictation_or_spoil_the_next_one()
    {
        var down = new HashSet<ushort>();
        var pair = Pair(new Shortcut(Keys.Alt, Keys.Win));
        pair.IsDown = down.Contains;
        down.Add(Keys.LCtrl);
        Key(pair, Keys.LCtrl, true);
        down.Clear(); // let go unseen
        down.Add(Keys.LWin);
        Assert.Equal("", Key(pair, Keys.LWin, true).Signals); // the Start menu, not a dictation
        Key(pair, Keys.LWin, false);
        down.Clear();
        // A letter typed, then the real thing: it starts first time.
        Key(pair, A, true);
        Key(pair, A, false);
        down.Add(Keys.LCtrl);
        Key(pair, Keys.LCtrl, true);
        down.Add(Keys.LWin);
        Assert.Equal("Dictate:Down", Key(pair, Keys.LWin, true).Signals);
    }

    [Fact]
    public void While_talking_nothing_is_second_guessed()
    {
        var down = new HashSet<ushort>();
        var pair = Pair(new Shortcut(Keys.Ctrl, Tab));
        pair.IsDown = down.Contains;
        down.Add(Keys.LCtrl);
        Key(pair, Keys.LCtrl, true);
        Assert.Equal("Command:Down", Key(pair, Tab, true).Signals);
        // Tab repeats while held: still hidden, still one command.
        Assert.Equal((Verdict.Swallow, ""), Key(pair, Tab, true));
        Assert.Equal("Command:Up", Key(pair, Tab, false).Signals);
    }
}
