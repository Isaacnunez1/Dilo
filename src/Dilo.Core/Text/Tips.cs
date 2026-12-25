namespace Dilo.Core.Text;

/// <summary>One thing Dilo can do that this person hasn't found yet, said in the pill.</summary>
public sealed record Tip(string Id, string Text);

/// <summary>
/// A tip now and then, for what someone hasn't tried: each one once ever, never more than one a day, and only about
/// something they'd have used by now if they knew of it. Nobody reads a manual; this is the manual, a line at a time.
/// </summary>
public static class Tips
{
    /// <param name="dictations">How many times they've dictated, ever.</param>
    /// <param name="commands">How many commands they've given, ever.</param>
    /// <param name="snippets">How many saved phrases they have.</param>
    /// <param name="seen">The tips already shown.</param>
    /// <param name="lastDay">The day the last tip was shown ("2026-12-22"), or "".</param>
    public static Tip? Next(int dictations, int commands, int snippets, IReadOnlyCollection<string> seen, string lastDay, string today,
        string dictateKey, string commandKey, bool afterCommand)
    {
        if (lastDay == today) return null;
        Tip? Unless(string id, bool fits, string text) => fits && !seen.Contains(id) ? new Tip(id, text) : null;
        return (afterCommand ? null : Unless("commands", dictations >= 5 && commands == 0,
                $"Tip: Dilo does things too. Hold {commandKey} and say “go to Chrome”, or ask “what can I say?”"))
            ?? (afterCommand ? Unless("more", commands >= 4, "Tip: “more” or “again” repeats your last command, and “keep scrolling” goes on until you say “stop”.") : null)
            ?? (afterCommand ? Unless("back", commands >= 12, "Tip: after a command takes you somewhere, “take me back” returns you to where you were.") : null)
            ?? (afterCommand ? null : Unless("fix", dictations >= 10,
                $"Tip: a word came out wrong? Hold {dictateKey} and say “delete” and the words, or “I said Henderson, not Anderson”."))
            ?? (afterCommand ? null : Unless("phrases", dictations >= 25 && snippets == 0,
                "Tip: something you write again and again (an address, a sign-off)? Save it under a few words in Dilo's window, then just say those words."))
            ?? (afterCommand ? null : Unless("edit", dictations >= 40,
                $"Tip: with {dictateKey} held you can also say “scratch that”, “new paragraph”, or “delete the last sentence”."));
    }
}
