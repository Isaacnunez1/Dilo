using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public class ChangesTests
{
    [Fact]
    public void Unchanged_text_has_no_changed_pieces()
    {
        var p = Changes.Compare("Hello there, how are you?", "Hello there, how are you?");
        Assert.Equal("Hello there, how are you?", string.Concat(p.Select(x => x.Text)));
        Assert.DoesNotContain(p, x => x.Changed);
    }

    [Fact]
    public void Punctuation_and_capitals_alone_are_not_changes()
    {
        var p = Changes.Compare("hello there how are you", "Hello there, how are you?");
        Assert.DoesNotContain(p, x => x.Changed);
    }

    [Fact]
    public void A_run_of_changed_words_is_one_piece_and_swaps_back()
    {
        var heard = "Send the deck to the no terra team.";
        var typed = "Send the deck to the Noctera team.";
        var p = Changes.Compare(heard, typed);
        Assert.Equal(typed, string.Concat(p.Select(x => x.Text)));
        var i = p.ToList().FindIndex(x => x.Changed);
        Assert.Equal("Noctera ", p[i].Text);
        Assert.Equal("no terra", p[i].Heard);
        Assert.Equal("Send the deck to the no terra team.", Changes.Swap(p, i, p[i].Heard!));
    }

    [Fact]
    public void A_changed_word_keeps_its_punctuation_when_swapped()
    {
        var p = Changes.Compare("We should meat.", "We should meet.");
        var i = p.ToList().FindIndex(x => x.Changed);
        Assert.Equal("meat", p[i].Heard);
        Assert.Equal("We should meat.", Changes.Swap(p, i, "meat"));
        Assert.Equal("We should meet.", Changes.Swap(p, i, "meet"));
    }

    [Fact]
    public void Any_word_can_be_swapped()
    {
        var p = Changes.Compare("Call Ana today.", "Call Ana today.");
        Assert.Equal("Call Anna today.", Changes.Swap(p, 1, "Anna"));
        Assert.Equal("Call Ana.", Changes.Swap(p, 2, ""));
    }

    [Fact]
    public void Alternatives_offer_what_was_heard_and_similar_own_words()
    {
        var p = Changes.Compare("ask core bit", "Ask Corbit");
        var changed = p.Single(x => x.Changed);
        var alts = Alternatives.For(changed, ["QoreBit", "Noctera"]);
        Assert.Equal("core bit", alts[0]);
        Assert.Contains("QoreBit", alts);
        Assert.DoesNotContain("Noctera", alts);
    }
}
