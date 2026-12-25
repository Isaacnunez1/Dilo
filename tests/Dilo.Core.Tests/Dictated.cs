using Dilo.Core.Text;

namespace Dilo.Core.Tests;

/// <summary>What the dictation key does with something said, given the text that's in the box.</summary>
internal static class Dictated
{
    /// <summary>A text that has nothing to do with anything said in the tests.</summary>
    public const string Elsewhere = "Quarterly figures look fine to me. We can go over them whenever suits. ";

    /// <summary>
    /// "" when it's typed; "Offer" when nothing happens and the pill offers to type it; otherwise the command's kind.
    /// A delete that names words ("delete the old files") is only a command when the words are there.
    /// </summary>
    public static string Outcome(string said, string text = Elsewhere)
    {
        var command = Commands.Parse(said);
        if (command.Kind is CommandKind.None or CommandKind.Navigate) return "";
        if (command.Kind != CommandKind.Delete) return command.Kind.ToString();
        var part = DeletePart.Parse(command.Instruction, bare: true)!;
        if (part.Remove(text) is not null) return "Delete";
        return part.Missed(text) switch { DeletePart.Miss.Words => "", DeletePart.Miss.Perhaps => "Offer", _ => "Delete" };
    }

    /// <summary>Nothing in the text is touched: the words are typed, or at most the pill asks.</summary>
    public static bool LeftAlone(string said, string text = Elsewhere) => Outcome(said, text) is "" or "Offer" && Outcome(said, "") == "";

    /// <summary>The text once the delete is done, or null when nothing goes.</summary>
    public static string? After(string said, string before, string after = "")
    {
        var command = Commands.Parse(said);
        if (command.Kind != CommandKind.Delete) return null;
        return DeletePart.Parse(command.Instruction, bare: true)?.Remove(before, "", after) is { } r ? (before + after)[..r.Start] + r.Insert + (before + after)[r.End..] : null;
    }
}
