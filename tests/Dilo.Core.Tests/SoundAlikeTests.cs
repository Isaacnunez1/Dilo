using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public class SoundAlikeTests
{
    private static readonly string[] Words = ["Noctera", "QoreBit", "Afina", "Dilo", "Isaac"];

    [Theory]
    [InlineData("I pushed the fix to noctera last night.", "I pushed the fix to Noctera last night.")]
    [InlineData("Open core bit and ask the team.", "Open QoreBit and ask the team.")]
    [InlineData("Open Qore Bit now", "Open QoreBit now")]
    [InlineData("Run a fina before you game.", "Run Afina before you game.")]
    [InlineData("Ask dilo to type it.", "Ask Dilo to type it.")]
    [InlineData("Send it to noktera.", "Send it to Noctera.")]
    public void Puts_your_words_in(string heard, string expected) => Assert.Equal(expected, SoundAlike.Apply(heard, Words).Text);

    [Theory]
    [InlineData("The core of the bit is fine.")]
    [InlineData("Can you find a better one?")]
    [InlineData("It's a nice day for a walk.")]
    [InlineData("We need more data tomorrow.")]
    [InlineData("Dial the office later.")]
    [InlineData("Is that okay?")]
    public void Leaves_ordinary_words_alone(string text) => Assert.Equal(text, SoundAlike.Apply(text, Words).Text);

    [Fact]
    public void Reports_what_it_changed()
    {
        var (_, fixes) = SoundAlike.Apply("core bit and noctera", Words);
        Assert.Equal([new Fix("core bit", "QoreBit"), new Fix("noctera", "Noctera")], fixes);
    }

    [Fact]
    public void Nothing_to_do_without_words() => Assert.Equal("core bit", SoundAlike.Apply("core bit", []).Text);
}
