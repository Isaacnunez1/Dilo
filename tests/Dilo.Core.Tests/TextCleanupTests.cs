using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public class TextCleanupTests
{
    [Theory]
    [InlineData("  hello   world ", "Hello world")]
    [InlineData("so , what do you think ?", "So, what do you think?")]
    [InlineData("\"quoted\" start", "\"Quoted\" start")]
    [InlineData("iPhone stays", "iPhone stays")]
    [InlineData("", "")]
    public void Tidies(string input, string expected) => Assert.Equal(expected, TextCleanup.Clean(input));

    [Fact]
    public void Joins_pieces_and_drops_what_whisper_hears_in_silence()
    {
        var text = TextCleanup.Clean(["[BLANK_AUDIO]", "send the file to Ana.", "Thank you.", "(music)", "then call me."]);
        // "Thank you." in the middle of more is something the person said.
        Assert.Equal("Send the file to Ana. Thank you. then call me.", text);
        Assert.Equal("", TextCleanup.Clean(["[BLANK_AUDIO]", "you"]));
    }

    [Fact]
    public void Removes_sound_labels_inside_a_sentence_but_keeps_real_brackets()
    {
        Assert.Equal("Okay so the plan works.", TextCleanup.Clean("okay [laughs] so the plan (coughs) works."));
        Assert.Equal("Call me (after lunch).", TextCleanup.Clean("call me (after lunch)."));
    }

    [Fact]
    public void Silence_only_is_empty() => Assert.Equal("", TextCleanup.Clean(["[BLANK_AUDIO]", " you "]));

    [Theory]
    [InlineData("Hi.", true, "Hi. ")]
    [InlineData("Hi.", false, "Hi.")]
    [InlineData("", true, "")]
    public void Space_after(string text, bool space, string expected) => Assert.Equal(expected, TextCleanup.ForTyping(text, space));
}
