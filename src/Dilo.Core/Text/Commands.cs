using System.Text;
using System.Text.RegularExpressions;

namespace Dilo.Core.Text;

public enum CommandKind { None, ScratchThat, Rewrite }

/// <summary>A dictation that's an instruction to Dilo rather than words to type.</summary>
public sealed record VoiceCommand(CommandKind Kind, string Instruction = "")
{
    public static readonly VoiceCommand None = new(CommandKind.None);
}

/// <summary>
/// Spots voice commands. A whole dictation that's only "scratch that" removes the last one; a short one that
/// starts like "make it more formal", "rewrite that as a list" or "translate this to Spanish" rewrites the
/// selected text, or the last dictation. Anything longer, or that doesn't start that way, is ordinary words.
/// "New line" and "new paragraph" said on their own between sentences become line breaks.
/// </summary>
public static partial class Commands
{
    /// <summary>A rewrite command is short; a longer dictation that happens to start with "make it" is just words.</summary>
    public const int MostWords = 14;

    public static VoiceCommand Parse(string heard)
    {
        var plain = Plain(heard);
        if (plain.Length == 0) return VoiceCommand.None;
        if (Scratch().IsMatch(plain)) return new VoiceCommand(CommandKind.ScratchThat);
        var words = plain.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        if (words < 2 || words > MostWords) return VoiceCommand.None;
        if (Rewrite().IsMatch(plain)) return new VoiceCommand(CommandKind.Rewrite, Instruction(heard));
        return VoiceCommand.None;
    }

    /// <summary>The instruction as said, tidied: "Make it more formal".</summary>
    private static string Instruction(string heard)
    {
        var t = heard.Trim().TrimEnd('.', '!', ' ');
        t = LeadSaid().Replace(t, "");
        return t.Length == 0 ? t : char.ToUpperInvariant(t[0]) + t[1..];
    }

    /// <summary>Lowercase words only, with a leading "Dilo," or "okay," dropped.</summary>
    private static string Plain(string s)
    {
        var b = new StringBuilder();
        foreach (var c in s.ToLowerInvariant()) b.Append(char.IsLetterOrDigit(c) || c == '\'' ? c : ' ');
        var t = Spaces().Replace(b.ToString(), " ").Trim();
        return Lead().Replace(t, "").Trim();
    }

    /// <summary>"New line" and "new paragraph", said on their own, as line breaks.</summary>
    public static string LineBreaks(string text)
    {
        var t = Breaks().Replace(text, m => m.Groups["p"].Success ? "\n\n" : "\n");
        // A sentence after a break starts with a capital.
        t = AfterBreak().Replace(t, m => m.Groups[1].Value + m.Groups[2].Value.ToUpperInvariant());
        return t.Trim(' ');
    }

    [GeneratedRegex(@"^(?:(?:hey |ok |okay )?dilo |okay |ok )")] private static partial Regex Lead();
    [GeneratedRegex(@"^(?:(?:hey,? |ok,? |okay,? )?dilo|okay|ok)[,.!]?\s+", RegexOptions.IgnoreCase)] private static partial Regex LeadSaid();
    [GeneratedRegex(@"^(?:scratch|delete|undo|erase|remove) (?:that|this|it|the last one|what i (?:just )?said)(?: please)?$")]
    private static partial Regex Scratch();
    [GeneratedRegex(@"^(?:make (?:it|that|this|them)|rewrite (?:it|that|this)|rephrase (?:it|that|this)|reword (?:it|that|this)|turn (?:it|that|this) into|change (?:it|that|this) (?:to|into)|translate (?:it|that|this)|summari[sz]e (?:it|that|this)|shorten (?:it|that|this)|fix the (?:grammar|spelling)|clean (?:it|that|this) up|format (?:it|that|this)|put (?:it|that|this) (?:in|into|as))\b")]
    private static partial Regex Rewrite();
    [GeneratedRegex(@"(?:(?<=^)|(?<=[.!?,;:]))\s*\bnew (?:(?<p>paragraph)|line)\b[.!?,;:]?\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Breaks();
    [GeneratedRegex(@"(\n)([a-z])")] private static partial Regex AfterBreak();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
