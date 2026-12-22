using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public class EditLearnerTests
{
    private static string Found(string? before, string typed, string now) =>
        string.Join("; ", EditLearner.Find(before, typed, now).Select(f => $"{f.Was}>{f.Now}"));

    [Theory]
    // A name the engine got wrong, retyped by hand.
    [InlineData("", "Go to the core bit chat and say hello.", "Go to the QoreBit chat and say hello.", "core bit>QoreBit")]
    [InlineData("", "I pushed the fix to no terra this morning.", "I pushed the fix to Noctera this morning.", "no terra>Noctera")]
    [InlineData("Hi Sam. ", "Ask cloud to review the pull request.", "Hi Sam. Ask Claude to review the pull request.", "cloud>Claude")]
    // Only its capital.
    [InlineData("", "We use claude for the reviews.", "We use Claude for the reviews.", "claude>Claude")]
    [InlineData("", "Open qorebit and check the logs.", "Open QoreBit and check the logs.", "qorebit>QoreBit")]
    // The last word, with nothing after it.
    [InlineData("", "Send the report to Corbit", "Send the report to QoreBit", "Corbit>QoreBit")]
    // And the first, in a box that starts with it.
    [InlineData("", "Corbit is down again this morning.", "QoreBit is down again this morning.", "Corbit>QoreBit")]
    // In the middle of a longer text, with more written after.
    [InlineData("First line here.\n", "Tell Aisha the dylo build is green.", "First line here.\nTell Aisha the Dilo build is green. And thanks for the help.", "dylo>Dilo")]
    public void A_word_put_right_by_hand_is_learned(string before, string typed, string now, string learned) =>
        Assert.Equal(learned, Found(before, typed, now));

    [Theory]
    // Reworded, not misheard.
    [InlineData("", "That was a great meeting today.", "That was a fine meeting today.")]
    [InlineData("", "Can we move the review to Thursday afternoon?", "Can we move the review to Friday morning?")]
    // Grammar: right here, wrong elsewhere.
    [InlineData("", "I walk to the office yesterday.", "I walked to the office yesterday.")]
    [InlineData("", "Put it over their on the desk.", "Put it over there on the desk.")]
    // A sentence given its capital because of where it now stands.
    [InlineData("", "thanks for the notes from monday.", "Thanks for the notes from monday.")]
    // Nothing changed, something added, or the text is gone (sent).
    [InlineData("", "See you at five.", "See you at five.")]
    [InlineData("", "See you at five.", "See you at five. Bring the laptop.")]
    [InlineData("", "See you at five.", "")]
    [InlineData("", "See you at five.", "A different message altogether, written after the first was sent.")]
    // Half a word, caught while it was being typed.
    [InlineData("", "Go to the core bit chat now.", "Go to the Qo chat now.")]
    // The whole thing rewritten.
    [InlineData("", "Let me know when you are free.", "Ping me whenever works for you.")]
    public void What_isnt_a_correction_of_the_hearing_teaches_nothing(string before, string typed, string now) =>
        Assert.Equal("", Found(before, typed, now));

    [Fact]
    public void The_same_words_elsewhere_on_a_long_page_dont_count()
    {
        var page = string.Join(" ", Enumerable.Repeat("the build is green and the report is ready", 200));
        Assert.Empty(EditLearner.Find("", "Corbit build report", page));
    }

    [Fact]
    public void What_was_learned_is_put_in_next_time()
    {
        var learned = new List<LearnedFix>();
        foreach (var fix in EditLearner.Find("", "Go to the core bit chat.", "Go to the QoreBit chat.")) Learning.Learn(learned, fix.Was, fix.Now);
        Assert.Equal("Open the QoreBit dashboard.", Learning.Apply("Open the core bit dashboard.", learned).Text);
    }
}
