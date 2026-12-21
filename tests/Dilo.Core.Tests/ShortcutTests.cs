using Dilo.Core.Input;
using Dilo.Core.Storage;
using K = Dilo.Core.Input.Keys;

namespace Dilo.Core.Tests;

public class ShortcutTests
{
    private const ushort A = 0x41, D = 0x44, F9 = 0x78;

    /// <summary>Feeds key presses ("+" down, "-" up) and returns what Dilo did and heard.</summary>
    private static (List<Verdict> Verdicts, List<Signal> Signals) Play(ShortcutMatcher m, params (ushort Vk, bool Down)[] keys)
    {
        var verdicts = new List<Verdict>();
        var signals = new List<Signal>();
        foreach (var (vk, down) in keys)
        {
            verdicts.Add(m.Key(vk, down, out var s));
            if (s != Signal.None) signals.Add(s);
        }
        return (verdicts, signals);
    }

    private static (ushort, bool) Dn(ushort k) => (k, true);
    private static (ushort, bool) Up(ushort k) => (k, false);

    [Fact]
    public void Names_and_order()
    {
        Assert.Equal("Ctrl + Shift + Space", new Shortcut(K.Space, K.Shift, K.Ctrl).Name);
        Assert.Equal("Ctrl + Win", DiloSettings.Describe(TalkKey.CtrlWin));
        Assert.Equal("F8", DiloSettings.Describe(TalkKey.F8));
        Assert.Equal("Right Alt", new Shortcut(K.RAlt).Name);
    }

    [Fact]
    public void Pressed_keys_become_either_side_in_a_combination_but_keep_their_side_alone()
    {
        Assert.Equal(new Shortcut(K.Ctrl, K.Space), Shortcut.FromPressed([K.RCtrl, K.Space]));
        Assert.Equal(new Shortcut(K.Ctrl, K.Win), Shortcut.FromPressed([K.LCtrl, K.RWin]));
        Assert.Equal(new Shortcut(K.RAlt), Shortcut.FromPressed([K.RAlt]));
    }

    [Theory]
    [InlineData(new ushort[] { K.Ctrl, K.Win }, null)]
    [InlineData(new ushort[] { K.Ctrl, K.Space }, null)]
    [InlineData(new ushort[] { K.Ctrl, K.Shift, A }, null)]
    [InlineData(new ushort[] { F9 }, null)]
    [InlineData(new ushort[] { K.CapsLock }, null)]
    [InlineData(new ushort[] { K.RAlt }, null)]
    [InlineData(new ushort[] { K.LCtrl }, "used all the time")]
    [InlineData(new ushort[] { K.RWin }, "used all the time")]
    [InlineData(new ushort[] { A }, "types something")]
    [InlineData(new ushort[] { K.Space }, "types something")]
    [InlineData(new ushort[] { K.Shift, A }, "types something")]
    [InlineData(new ushort[] { K.Ctrl, A, D }, "one key")]
    [InlineData(new ushort[] { K.Ctrl, K.Escape }, "Esc")]
    [InlineData(new ushort[] { }, "at least one")]
    public void Which_shortcuts_can_work(ushort[] keys, string? problem)
    {
        var p = new Shortcut(keys).Problem;
        if (problem is null) Assert.Null(p);
        else Assert.Contains(problem, p);
    }

    [Fact]
    public void Ctrl_win_starts_and_stops_without_hiding_keys_and_masks_win()
    {
        var m = new ShortcutMatcher(new Shortcut(K.Ctrl, K.Win));
        var (v, s) = Play(m, Dn(K.LCtrl), Dn(K.LWin), Up(K.LWin), Up(K.LCtrl));
        Assert.Equal([Signal.Down, Signal.Up], s);
        Assert.Equal([Verdict.Pass, Verdict.Pass, Verdict.SwallowAndMask, Verdict.Pass], v);
    }

    [Fact]
    public void A_windows_shortcut_drops_the_dictation_and_leaves_win_alone()
    {
        var m = new ShortcutMatcher(new Shortcut(K.Ctrl, K.Win));
        var (v, s) = Play(m, Dn(K.LCtrl), Dn(K.LWin), Dn(D), Up(D), Up(K.LWin), Up(K.LCtrl));
        Assert.Equal([Signal.Down, Signal.Spoiled], s);
        Assert.All(v, x => Assert.Equal(Verdict.Pass, x));
        // And it starts fresh after.
        Assert.Equal([Signal.Down, Signal.Up], Play(m, Dn(K.RCtrl), Dn(K.LWin), Up(K.RCtrl), Up(K.LWin)).Signals);
    }

    [Fact]
    public void Ctrl_c_then_win_is_not_a_dictation()
    {
        var m = new ShortcutMatcher(new Shortcut(K.Ctrl, K.Win));
        Assert.Empty(Play(m, Dn(K.LCtrl), Dn(0x43), Up(0x43), Dn(K.LWin), Up(K.LWin), Up(K.LCtrl)).Signals);
    }

    [Fact]
    public void Esc_cancels_and_is_hidden()
    {
        var m = new ShortcutMatcher(new Shortcut(K.Ctrl, K.Win));
        var (v, s) = Play(m, Dn(K.LCtrl), Dn(K.LWin), Dn(K.Escape), Up(K.Escape), Up(K.LWin), Up(K.LCtrl));
        Assert.Equal([Signal.Down, Signal.Escape], s);
        Assert.Equal(Verdict.Swallow, v[2]);
        Assert.Equal(Verdict.SwallowAndMask, v[4]); // Start stays shut
    }

    [Fact]
    public void Ctrl_space_hides_space_only_while_it_starts_a_dictation()
    {
        var m = new ShortcutMatcher(new Shortcut(K.Ctrl, K.Space));
        var (v, s) = Play(m, Dn(K.LCtrl), Dn(K.Space), Dn(K.Space), Up(K.Space), Up(K.LCtrl));
        Assert.Equal([Signal.Down, Signal.Up], s);
        Assert.Equal([Verdict.Pass, Verdict.Swallow, Verdict.Swallow, Verdict.Swallow, Verdict.Pass], v);
        // Space on its own still types.
        Assert.Equal([Verdict.Pass, Verdict.Pass], Play(m, Dn(K.Space), Up(K.Space)).Verdicts);
    }

    [Fact]
    public void Letting_go_of_ctrl_first_stops_it_and_the_late_key_up_stays_hidden()
    {
        var m = new ShortcutMatcher(new Shortcut(K.Ctrl, K.Space));
        var (v, s) = Play(m, Dn(K.LCtrl), Dn(K.Space), Up(K.LCtrl), Up(K.Space));
        Assert.Equal([Signal.Down, Signal.Up], s);
        Assert.Equal(Verdict.Swallow, v[3]);
    }

    [Fact]
    public void Alt_combination_masks_alt_so_no_menu_bar_opens()
    {
        var m = new ShortcutMatcher(new Shortcut(K.Alt, F9));
        var (v, s) = Play(m, Dn(K.LAlt), Dn(F9), Up(F9), Up(K.LAlt));
        Assert.Equal([Signal.Down, Signal.Up], s);
        Assert.Equal([Verdict.Pass, Verdict.Swallow, Verdict.Swallow, Verdict.SwallowAndMask], v);
    }

    [Fact]
    public void A_single_key_is_hidden_and_right_alt_stays_one_sided()
    {
        var m = new ShortcutMatcher(new Shortcut(K.RAlt));
        Assert.Equal([Signal.Down, Signal.Up], Play(m, Dn(K.RAlt), Dn(K.RAlt), Up(K.RAlt)).Signals);
        Assert.Equal([Verdict.Pass, Verdict.Pass], Play(m, Dn(K.LAlt), Up(K.LAlt)).Verdicts);
    }

    [Fact]
    public void Another_key_while_holding_a_single_key_drops_it()
    {
        var m = new ShortcutMatcher(new Shortcut(F9));
        Assert.Equal([Signal.Down, Signal.Spoiled], Play(m, Dn(F9), Dn(A), Up(A), Up(F9)).Signals);
    }

    [Fact]
    public void Settings_keep_the_own_shortcut_and_fall_back_when_it_cannot_work()
    {
        var s = new DiloSettings { TalkKey = TalkKey.Custom, CustomShortcut = [K.Ctrl, K.Shift, K.Space] };
        Assert.Equal("Ctrl + Shift + Space", s.TalkKeyName);
        s.CustomShortcut = [A];
        Assert.Equal("Ctrl + Win", s.TalkKeyName);
        s.CustomShortcut = null;
        Assert.Equal("Ctrl + Win", s.TalkKeyName);
        Assert.Equal("Right Alt", new DiloSettings { TalkKey = TalkKey.RightAlt }.TalkKeyName);

        var path = Path.Combine(Path.GetTempPath(), $"dilo-{Guid.NewGuid():N}.json");
        new DiloSettings { TalkKey = TalkKey.Custom, CustomShortcut = [K.Alt, F9] }.Save(path);
        Assert.Equal("Alt + F9", DiloSettings.Load(path).TalkKeyName);
        File.Delete(path);
    }
}
