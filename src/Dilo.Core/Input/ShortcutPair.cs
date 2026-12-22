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

    /// <summary>Pressing this key now would start one of the shortcuts.</summary>
    public bool Ready(ushort vk) => Dictate.Ready(vk) || Command.Ready(vk) || Send?.Ready(vk) == true;

    /// <summary>One of the shortcuts uses a mouse button.</summary>
    public bool UsesMouse => new[] { Dictate.Shortcut, Command.Shortcut, Send?.Shortcut }.Any(s => s?.Keys.Any(Keys.IsMouse) == true);

    public void Reset()
    {
        Dictate.Reset();
        Command.Reset();
        Send?.Reset();
    }

    private long _since;

    /// <param name="now">The time in milliseconds (the system's count), to tell keys pressed together from a key that slips in later.</param>
    public Verdict Key(ushort vk, bool down, out IReadOnlyList<(KeyRole Role, Signal Signal)> signals, long? now = null)
    {
        var time = now ?? Environment.TickCount64;
        // Keys pressed one right after another are one shortcut being put together (Ctrl, Win, then Shift for
        // Ctrl + Shift + Win). A key that joins later, while one is held and being talked into, is a slip of the finger.
        var busy = (Dictate.Active || Command.Active || Send?.Active == true) && time - _since > 400;
        var verdict = Dictate.Key(vk, down, out var first);
        var b = Command.Key(vk, down, out var second);
        var third = Signal.None;
        var c = Send?.Key(vk, down, out third) ?? verdict;

        // Only one shortcut at a time. A key that slips in while one is held doesn't start another (Shift, while
        // dictating with Ctrl + Win, isn't the send key); and when one press completes two of them at once
        // (Ctrl + Win and Ctrl + Shift + Win), it's the one with more keys that was meant.
        var starting = new List<ShortcutMatcher>(3);
        if (first == Signal.Down) starting.Add(Dictate);
        if (second == Signal.Down) starting.Add(Command);
        if (third == Signal.Down && Send is not null) starting.Add(Send);
        if (starting.Count > 0 && (busy || starting.Count > 1))
        {
            var meant = busy ? null : starting.MaxBy(m => m.Shortcut.Keys.Count);
            foreach (var m in starting.Where(m => !ReferenceEquals(m, meant))) m.Drop();
            if (!ReferenceEquals(meant, Dictate) && first == Signal.Down) first = Signal.None;
            if (!ReferenceEquals(meant, Command) && second == Signal.Down) second = Signal.None;
            if (!ReferenceEquals(meant, Send) && third == Signal.Down) third = Signal.None;
        }
        if (first == Signal.Down || second == Signal.Down || third == Signal.Down) _since = time;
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
