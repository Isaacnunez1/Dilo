using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public sealed class SpokenMarksTests
{
    [Theory]
    [InlineData("Are you coming question mark", "Are you coming?")]
    [InlineData("Are you coming? Question mark.", "Are you coming?")]
    [InlineData("Are you coming, question mark?", "Are you coming?")]
    [InlineData("What are you saying question mark", "What are you saying?")]
    [InlineData("What is it, question mart.", "What is it?")]
    [InlineData("What time is it question mark and can you bring the deck", "What time is it? And can you bring the deck")]
    [InlineData("We did it exclamation point", "We did it!")]
    [InlineData("What a day exclamation mark. see you soon.", "What a day! See you soon.")]
    // Talked about, not said as punctuation.
    [InlineData("I keep saying the words question mark and it types something else.", "I keep saying the words question mark and it types something else.")]
    [InlineData("I say question mark and it types something else.", "I say question mark and it types something else.")]
    [InlineData("Put a question mark at the end.", "Put a question mark at the end.")]
    [InlineData("It shows question mark instead of the name.", "It shows question mark instead of the name.")]
    [InlineData("That was the question Mark asked.", "That was the question Mark asked.")]
    [InlineData("Any question? Mark will answer.", "Any question? Mark will answer.")]
    public void Spoken_marks_become_symbols(string said, string typed) => Assert.Equal(typed, SpokenMarks.Apply(said));

    [Theory]
    [InlineData("Question mark.", "?")]
    [InlineData("Exclamation point", "!")]
    public void A_mark_on_its_own_is_a_command(string said, string mark) =>
        Assert.Equal(new VoiceCommand(CommandKind.Mark, mark), Commands.Parse(said));

    [Theory]
    [InlineData("Are you coming. ", 2)]
    [InlineData("Are you coming", 0)]
    [InlineData("Are you coming ", 1)]
    [InlineData("Line one.\n", 0)]
    [InlineData("", 0)]
    public void A_mark_replaces_the_end_of_the_sentence(string before, int chars) => Assert.Equal(chars, SpokenMarks.TailToReplace(before));

    [Fact]
    public void It_works_together_with_enter() =>
        Assert.Equal("Are you coming?", Commands.BeforeEnter(SpokenMarks.Apply("Are you coming question mark, enter.")));
}
