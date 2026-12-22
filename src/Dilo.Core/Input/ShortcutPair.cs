namespace Dilo.Core.Input;

/// <summary>Which of Dilo's two keys: the one that types what's said, or the one that carries it out.</summary>
public enum KeyRole { Dictate, Command }

/// <summary>
/// The dictation shortcut and the command shortcut, followed side by side. Each key goes to both; what Windows
/// gets to see is the stricter of the two answers. Signals that end something (let go, spoiled, Esc) come before
/// one that starts something, so moving from one shortcut to the other (Ctrl + Win, then Alt as well) ends the
/// first before the second begins.
/// </summary>
public sealed class ShortcutPair(Shortcut dictate, Shortcut command)
{
    public ShortcutMatcher Dictate { get; } = new(dictate);
    public ShortcutMatcher Command { get; } = new(command);

    public void Reset()
    {
        Dictate.Reset();
        Command.Reset();
    }

    public Verdict Key(ushort vk, bool down, out IReadOnlyList<(KeyRole Role, Signal Signal)> signals)
    {
        var a = Dictate.Key(vk, down, out var first);
        var b = Command.Key(vk, down, out var second);
        var raised = new List<(KeyRole, Signal)>(2);
        if (first is not (Signal.None or Signal.Down)) raised.Add((KeyRole.Dictate, first));
        if (second is not (Signal.None or Signal.Down)) raised.Add((KeyRole.Command, second));
        if (first == Signal.Down) raised.Add((KeyRole.Dictate, first));
        if (second == Signal.Down) raised.Add((KeyRole.Command, second));
        signals = raised;
        return (Verdict)Math.Max((int)a, (int)b);
    }
}
