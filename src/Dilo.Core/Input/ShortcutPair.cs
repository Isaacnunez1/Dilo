namespace Dilo.Core.Input;

/// <summary>Which of Dilo's keys: the one that types what's said, the one that carries it out, or the one that sends it to a chat elsewhere.</summary>
public enum KeyRole { Dictate, Command, Send }

/// <summary>
/// Dilo's shortcuts, followed side by side. Each key goes to all of them; what Windows gets to see is the strictest
/// of the answers. Signals that end something (let go, spoiled, Esc) come before one that starts something, so
/// moving from one shortcut to another (Ctrl + Win, then Alt as well) ends the first before the second begins.
/// </summary>
public sealed class ShortcutPair(Shortcut dictate, Shortcut command, Shortcut? send = null)
{
    public ShortcutMatcher Dictate { get; } = new(dictate);
    public ShortcutMatcher Command { get; } = new(command);
    /// <summary>The "send to a chat" shortcut; null while that key is switched off.</summary>
    public ShortcutMatcher? Send { get; private set; } = send is null ? null : new(send);

    public Shortcut? SendShortcut
    {
        get => Send?.Shortcut;
        set
        {
            if (value is null) Send = null;
            else if (Send is { } matcher) matcher.Shortcut = value;
            else Send = new(value);
        }
    }

    public void Reset()
    {
        Dictate.Reset();
        Command.Reset();
        Send?.Reset();
    }

    public Verdict Key(ushort vk, bool down, out IReadOnlyList<(KeyRole Role, Signal Signal)> signals)
    {
        var verdict = Dictate.Key(vk, down, out var first);
        var b = Command.Key(vk, down, out var second);
        var third = Signal.None;
        var c = Send?.Key(vk, down, out third) ?? verdict;
        var raised = new List<(KeyRole, Signal)>(3);
        foreach (var starts in new[] { false, true })
        {
            if (first != Signal.None && first == Signal.Down == starts) raised.Add((KeyRole.Dictate, first));
            if (second != Signal.None && second == Signal.Down == starts) raised.Add((KeyRole.Command, second));
            if (third != Signal.None && third == Signal.Down == starts) raised.Add((KeyRole.Send, third));
        }
        signals = raised;
        return (Verdict)Math.Max(Math.Max((int)verdict, (int)b), (int)c);
    }
}
