using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

public enum BackKind { None, Back, PutBack }

/// <summary>
/// "Take me back": to the window the person was in before the last command took them somewhere.
/// "Put it back": the window Dilo just moved, sized or minimized goes back to how it was.
/// </summary>
public static partial class BackAsk
{
    public static BackKind Parse(string said)
    {
        var t = Habits.Norm(said);
        foreach (var lead in new[] { "dilo ", "okay ", "ok ", "now ", "please " })
            if (t.StartsWith(lead, StringComparison.Ordinal)) t = t[lead.Length..];
        if (t.EndsWith(" please", StringComparison.Ordinal)) t = t[..^7];
        if (Back().IsMatch(t)) return BackKind.Back;
        if (PutBack().IsMatch(t)) return BackKind.PutBack;
        return BackKind.None;
    }

    /// <summary>"Undo that" is about the window only right after Dilo moved one; otherwise it's the app's own undo.</summary>
    public static bool IsPlainUndo(string said) => Habits.Norm(said) is "undo that" or "undo" or "undo it";

    [GeneratedRegex(@"^(?:take|bring|get|put) me back(?: (?:to )?(?:where i was|there|to (?:the|my) (?:last|previous|other) (?:window|app|one)))?$|^(?:go|switch|jump|head) back to (?:where i was|what i was doing|(?:the|my) (?:last|previous) (?:window|app|one)|the window i was in)$|^back to (?:where i was|what i was doing|(?:the|my) (?:last|previous) (?:window|app))$|^(?:the |my )?(?:previous|last) (?:window|app)$|^switch back$|^return(?: me)? to where i was$")]
    private static partial Regex Back();

    [GeneratedRegex(@"^(?:put|move|set) (?:it|that|this|the window|that window) back(?: (?:to )?(?:where|how) it was)?$|^undo (?:the|that) (?:move|resize|snap)$|^(?:put|move) (?:it|that) (?:back )?where it was$")]
    private static partial Regex PutBack();
}
