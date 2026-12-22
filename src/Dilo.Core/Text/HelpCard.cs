using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

/// <summary>One line of "What can I say?": something to say, and what it does.</summary>
public sealed record HelpLine(string Say, string Does);

/// <summary>
/// "What can I say?": a short list that fits where the person is right now (a browser, a text box, two screens),
/// with what they taught Dilo themselves at the end. Short on purpose: it's read at a glance, not studied.
/// </summary>
public static partial class HelpCard
{
    /// <summary>Was help asked for? With an open microphone only a whole question counts, not the word "help" from across the room.</summary>
    public static bool Asked(string said, bool handsFree)
    {
        var t = Habits.Norm(said);
        if (t.StartsWith("dilo ", StringComparison.Ordinal)) t = t[5..];
        if (t.StartsWith("hey dilo ", StringComparison.Ordinal)) t = t[9..];
        if (Whole().IsMatch(t)) return true;
        return !handsFree && t is "help" or "help me" or "commands";
    }

    [GeneratedRegex(@"^(?:so )?(?:what (?:can|could|do|should) i (?:say|tell you|ask(?: you)?(?: for)?)(?: here| now| to you)?|what can you do(?: here| for me| now)?|what (?:are|were) (?:the|my|your|dilo's) commands|what commands (?:are there|do you (?:have|know|understand)|can i (?:use|say))|(?:show|give|tell) me (?:the |your |all the )?commands|show (?:the |your )?commands|list (?:the |your )?commands|how do i use (?:this|you|dilo)|help me out|what do i say)$")]
    private static partial Regex Whole();

    public static IReadOnlyList<HelpLine> For(bool browser, bool canWrite, int screens, string? sendTo, IReadOnlyList<Habit>? habits = null)
    {
        var lines = new List<HelpLine>
        {
            new("“Go to Claude” · “open Excel” · “go to gmail.com”", "Any window, tab, app or site, by its name"),
            new("“Click Save” · or just say a number you see", "Anything on the screen. Numbers appear while you hold the key"),
        };
        if (browser)
        {
            lines.Add(new("“New tab” · “close tab” · “next tab” · “go back”", "Getting around the browser"));
            lines.Add(new("“Search for flights to Lisbon”", "Looks it up"));
        }
        lines.Add(new("“Scroll down” · “more” · “keep scrolling” · “stop”", "“More” and “again” repeat whatever you did last"));
        if (canWrite) lines.Add(new("“Type see you at three” · “press enter”", "Writes where the cursor is"));
        lines.Add(screens > 1
            ? new("“Move it to the other monitor” · “maximize it” · “put it back”", "Windows where you want them")
            : new("“Maximize it” · “snap left” · “put it back” · “close it”", "The window in front"));
        lines.Add(new("“Take me back”", "The window you were in before your last command"));
        if (!string.IsNullOrWhiteSpace(sendTo)) lines.Add(new($"“Tell {sendTo} to …”", "Sent to your chat; you stay where you are"));
        lines.Add(new("“Go to Chrome, new tab and search for the weather”", "Several steps in one breath"));
        foreach (var h in (habits ?? []).Where(h => h.Kind == Habits.Phrase && h.Times >= Habits.Enough).Take(2))
            lines.Add(new($"“{h.Key}”", $"You taught Dilo this: {h.Value.TrimEnd('.')}"));
        return lines;
    }
}
