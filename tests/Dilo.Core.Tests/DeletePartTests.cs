using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public sealed class DeletePartTests
{
    private const string Text = "Hi Ana. The review is on Monday, then lunch with the Noctera team on Friday. See you at five. ";

    private static string? After(string said, string text, int dictationStart = 0) =>
        DeletePart.Parse(said) is { } d && d.In(text, dictationStart) is { } cut ? text[..cut.Start] + cut.Left : null;

    [Theory]
    [InlineData("Delete the past three words.", "Hi Ana. The review is on Monday, then lunch with the Noctera team on Friday. See ")]
    [InlineData("Delete the last word", "Hi Ana. The review is on Monday, then lunch with the Noctera team on Friday. See you at ")]
    [InlineData("Delete last 2 words.", "Hi Ana. The review is on Monday, then lunch with the Noctera team on Friday. See you ")]
    [InlineData("Remove the last couple of words, please.", "Hi Ana. The review is on Monday, then lunch with the Noctera team on Friday. See you ")]
    [InlineData("Delete the last sentence.", "Hi Ana. The review is on Monday, then lunch with the Noctera team on Friday. ")]
    [InlineData("The lead the last sentence.", "Hi Ana. The review is on Monday, then lunch with the Noctera team on Friday. ")]
    [InlineData("Delete the last two sentences.", "Hi Ana. ")]
    [InlineData("Delete the whole paragraph.", "")]
    [InlineData("Delete the first sentence.", "The review is on Monday, then lunch with the Noctera team on Friday. See you at five. ")]
    [InlineData("Delete everything from Monday to Friday.", "Hi Ana. The review is on. See you at five. ")]
    [InlineData("Or delete everything from the word then to the word Friday.", "Hi Ana. The review is on Monday. See you at five. ")]
    [InlineData("Delete from lunch with to Noctera team.", "Hi Ana. The review is on Monday, then on Friday. See you at five. ")]
    [InlineData("Delete everything from the to team.", "Hi Ana. The review is on Monday, then lunch with on Friday. See you at five. ")]
    [InlineData("Delete from see to the end.", "Hi Ana. The review is on Monday, then lunch with the Noctera team on Friday. ")]
    [InlineData("Delete everything after Monday.", "Hi Ana. The review is on Monday")]
    [InlineData("Delete the word Noctera.", "Hi Ana. The review is on Monday, then lunch with the team on Friday. See you at five. ")]
    [InlineData("Delete everything from Mondey to Friday.", "Hi Ana. The review is on. See you at five. ")]
    public void The_part_named_goes(string said, string left) => Assert.Equal(left, After(said, Text));

    private const string Said = "Make it. So that it feels like I'm giving claude commands. And it's able to execute them flawlessly every time. ";

    private static string? Removed(string said, string before, string selected = "", string after = "") =>
        DeletePart.Parse(said)?.Remove(before, selected, after) is { } r ? (before + selected + after)[..r.Start] + "[" + r.Insert + "]" + (before + selected + after)[r.End..] : null;

    [Theory]
    // As it was heard: a full stop after a pause, "cloud" for "claude", and words that only point at it.
    [InlineData("Delete from. The highlighted cloud to the word execute.", "Make it. So that it feels like I'm giving []them flawlessly every time. ")]
    [InlineData("Delete from the word clawed to execute", "Make it. So that it feels like I'm giving []them flawlessly every time. ")]
    [InlineData("Delete everything from the word feels to the word commands.", "Make it. So that it[]. And it's able to execute them flawlessly every time. ")]
    [InlineData("Delete the word flawlessly.", "Make it. So that it feels like I'm giving claude commands. And it's able to execute them []every time. ")]
    [InlineData("Delete the last two words", "Make it. So that it feels like I'm giving claude commands. And it's able to execute them flawlessly []")]
    public void Only_the_stretch_named_is_touched(string said, string left) => Assert.Equal(left, Removed(said, Said));

    [Fact]
    public void The_text_after_the_cursor_counts_too()
    {
        // The cursor is in the middle; "claude" is selected ("the highlighted claude").
        var before = "Old claude notes. So that it feels like I'm giving ";
        var after = " commands. And it's able to execute them flawlessly. Later we execute again.";
        Assert.Equal("Old claude notes. So that it feels like I'm giving []them flawlessly. Later we execute again.",
            Removed("Delete from the highlighted cloud to the word execute", before, "claude", after));
        // No selection: the stretch nearest the cursor, never further than the first "execute" after it.
        Assert.Equal("Old claude notes. So that it feels like I'm giving []them flawlessly. Later we execute again.", Removed("Delete from claude to execute", before + "claude", "", after));
        // Inside a selection first.
        Assert.Equal("See you []Monday. Bye.", Removed("Delete the first sentence", "See you ", "Not now. Monday.", " Bye."));
        // Counted units and "to the end" stop at the cursor.
        Assert.Equal("One two[] four five", Removed("Delete the last word", "One two three", "", " four five"));
        Assert.Equal("One[] four five", Removed("Delete from two to the end", "One two three", "", " four five"));
    }

    [Theory]
    [InlineData("Replace cloud with Claude.", "Make it. So that it feels like I'm giving [C]laude commands. And it's able to execute them flawlessly every time. ")]
    [InlineData("Replace the word flawlessly with perfectly", "Make it. So that it feels like I'm giving claude commands. And it's able to execute them [perfect]ly every time. ")]
    [InlineData("Change the word commands to orders.", "Make it. So that it feels like I'm giving claude [order]s. And it's able to execute them flawlessly every time. ")]
    [InlineData("Replace make it with Do this", "[Do this]. So that it feels like I'm giving claude commands. And it's able to execute them flawlessly every time. ")]
    [InlineData("Delete everything between feels and commands.", "Make it. So that it feels[] commands. And it's able to execute them flawlessly every time. ")]
    [InlineData("Delete that last sentence.", "Make it. So that it feels like I'm giving claude commands. []")]
    [InlineData("Replace banana with apple", null)]
    [InlineData("Delete the highlighted text.", null)]
    public void More_ways_to_change_a_part(string said, string? left) => Assert.Equal(left, Removed(said, Said));

    [Fact]
    public void The_highlighted_text_is_the_selection()
    {
        Assert.Equal("One [] three", Removed("Delete the highlighted text", "One ", "two", " three"));
        Assert.Equal("One [] three", Removed("Delete what's selected.", "One ", "two", " three"));
        Assert.True(DeletePart.Parse("Delete the selection")!.IsSelection);
        Assert.True(DeletePart.Parse("Replace cloud with Claude")!.Replaces);
    }

    [Theory]
    [InlineData("Delete from the highlighted cloud to the word banana", true)]  // "claude" is there: a command that missed
    [InlineData("Delete everything from Tuesday to Sunday.", false)]           // nothing of it is there: words to type
    [InlineData("Delete the last forty sentences.", false)]
    public void A_miss_is_told_from_a_sentence(string said, bool mentions)
    {
        var part = DeletePart.Parse(said)!;
        Assert.Null(part.Remove(Said));
        Assert.Equal(mentions, part.Mentions(Said));
    }

    [Theory]
    [InlineData("Delete the last paragraph.", "One.\nTwo. Three.", "One.\n")]
    [InlineData("Delete the whole paragraph.", "One.\n\nTwo\nlines.", "One.\n\n")]
    [InlineData("Delete the last line.", "One.\n\nTwo\nlines.", "One.\n\nTwo\n")]
    [InlineData("Delete the last sentence.", "One.\nTwo at 3.5 percent", "One.\n")]
    public void Lines_and_paragraphs(string said, string text, string left) => Assert.Equal(left, After(said, text));

    [Fact]
    public void First_counts_from_the_last_dictation() =>
        Assert.Equal("Old text. Sentence two.", After("Delete the first sentence", "Old text. Sentence one. Sentence two.", 10));

    [Theory]
    [InlineData("Delete everything from Tuesday to Friday.")] // no Tuesday there: these are words to type
    [InlineData("Delete the word banana.")]
    [InlineData("Delete the last forty sentences.")]
    [InlineData("Delete the last nine sentences.")]
    public void Nothing_goes_when_it_is_not_there(string said) => Assert.Null(After(said, Text));

    [Theory]
    [InlineData("Delete the last sentence of the contract and send it back.")]
    [InlineData("I told Sam to delete the last three words.")]
    [InlineData("Please delete the old files from the server.")]
    [InlineData("Can you delete the last sentence?")] // may be meant for someone: the AI judges it
    [InlineData("The lead singer was great.")]
    [InlineData("The last three words were hard to read.")]
    [InlineData("Remove the last person from the list.")]
    public void Other_sentences_are_just_words(string said)
    {
        Assert.Null(DeletePart.Parse(said));
        Assert.Equal(CommandKind.None, Commands.Parse(said).Kind);
    }
}
