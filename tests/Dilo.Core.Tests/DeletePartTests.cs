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
