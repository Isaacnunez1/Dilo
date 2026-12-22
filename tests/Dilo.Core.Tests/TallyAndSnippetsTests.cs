using Dilo.Core.Storage;
using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public class TallyTests
{
    private static string Temp() => Path.Combine(Path.GetTempPath(), "dilo-tally-" + Guid.NewGuid().ToString("N") + ".json");

    [Fact]
    public void A_week_is_counted_and_time_saved_is_against_typing()
    {
        var path = Temp();
        var tally = new Tally(path);
        var today = new DateTime(2026, 12, 22, 10, 0, 0);
        tally.AddDictation(400, 180, 3, today);            // 400 words in 3 min: typing takes 10
        tally.AddDictation(400, 180, 0, today.AddDays(-2));
        tally.AddDictation(1000, 400, 0, today.AddDays(-9)); // not this week
        tally.AddCommand(today);
        var s = tally.Summary(today);
        Assert.Equal(800, s.WeekWords);
        Assert.Equal(14, s.WeekMinutesSaved);
        Assert.Equal(1, s.WeekCommands);
        Assert.Equal(1800, s.AllWords);
        Assert.True(s.WordsAMinute is > 100 and < 160);
        Assert.True(new Tally(path).Summary(today).Any); // kept on disk
        File.Delete(path);
    }

    [Fact]
    public void A_streak_counts_days_in_a_row_and_today_not_started_doesnt_break_it()
    {
        var tally = new Tally(Temp());
        var today = new DateTime(2026, 12, 22, 9, 0, 0);
        foreach (var back in new[] { 1, 2, 3, 5 }) tally.AddDictation(10, 5, 0, today.AddDays(-back));
        Assert.Equal(3, tally.Summary(today).Streak);
        tally.AddCommand(today);
        Assert.Equal(4, tally.Summary(today).Streak);
        Assert.Equal(0, tally.Summary(today.AddDays(3)).Streak);
    }

    [Fact]
    public void A_broken_file_starts_again_instead_of_stopping_Dilo()
    {
        var path = Temp();
        File.WriteAllText(path, "{ not json");
        var tally = new Tally(path);
        Assert.False(tally.Summary().Any);
        tally.AddDictation(5, 2);
        Assert.True(new Tally(path).Summary().Any);
        File.Delete(path);
    }

    [Theory]
    [InlineData(8, "8 min")]
    [InlineData(72, "1 h 12 min")]
    public void Minutes_read_plainly(int minutes, string shown) => Assert.Equal(shown, Tally.Minutes(minutes));
}

public class SnippetsTests
{
    private static readonly Snippet[] Mine = [new("my address", "12 Elm Street\nSpringfield"), new("calendar link", "https://cal.example/me"), new("sign off", "Best,\nIsaac")];

    [Theory]
    [InlineData("My address.", "my address")]
    [InlineData("Insert my address", "my address")]
    [InlineData("paste the address", "my address")]
    [InlineData("Address.", "my address")]
    [InlineData("My calendar link.", "calendar link")]
    [InlineData("Type my sign off.", "sign off")]
    public void Said_on_its_own_the_cue_is_found(string said, string cue) => Assert.Equal(cue, Snippets.Find(said, Mine)?.Cue);

    [Theory]
    [InlineData("Can you send it to my address by Friday?")]
    [InlineData("I'll paste the calendar link in the chat later today and then sign off for the weekend, see you.")]
    [InlineData("My address book is empty.")]
    [InlineData("")]
    public void Inside_a_sentence_the_words_are_just_words(string said) => Assert.Null(Snippets.Find(said, Mine));

    [Fact]
    public void A_cue_that_would_get_in_the_way_is_refused_with_a_reason()
    {
        Assert.Null(Snippets.Problem("my phone number", "555 0100", Mine));
        Assert.Contains("everyday word", Snippets.Problem("address", "x", []));
        Assert.Contains("already one of Dilo's commands", Snippets.Problem("scratch that", "x", []));
        Assert.Contains("already have one", Snippets.Problem("the address", "x", Mine));
        Assert.NotNull(Snippets.Problem("", "x", Mine));
        Assert.NotNull(Snippets.Problem("thing", " ", Mine));
    }
}

public class HelpCardTests
{
    [Theory]
    [InlineData("What can I say?")]
    [InlineData("Dilo, what can I say here?")]
    [InlineData("What can you do?")]
    [InlineData("Show me the commands.")]
    [InlineData("What are the commands?")]
    public void A_whole_question_asks_for_help_with_either_way_of_talking(string said)
    {
        Assert.True(HelpCard.Asked(said, handsFree: false));
        Assert.True(HelpCard.Asked(said, handsFree: true));
    }

    [Theory]
    [InlineData("Help.")]
    [InlineData("Commands")]
    public void One_word_only_counts_with_the_key_held(string said)
    {
        Assert.True(HelpCard.Asked(said, handsFree: false));
        Assert.False(HelpCard.Asked(said, handsFree: true));
    }

    [Theory]
    [InlineData("What can I say to make her feel better?")]
    [InlineData("I asked what can I say about that.")]
    [InlineData("Help me move the couch.")]
    [InlineData("Go to Chrome.")]
    public void Ordinary_sentences_dont(string said)
    {
        Assert.False(HelpCard.Asked(said, handsFree: false));
        Assert.False(HelpCard.Asked(said, handsFree: true));
    }

    [Fact]
    public void The_list_fits_where_the_person_is_and_stays_short()
    {
        var plain = HelpCard.For(browser: false, canWrite: false, screens: 1, sendTo: null);
        var busy = HelpCard.For(browser: true, canWrite: true, screens: 2, sendTo: "Claude",
            [new Habit(Habits.Phrase, "bring up my numbers", "Go to Excel.", 2), new Habit(Habits.Phrase, "once only", "Scroll down.", 1)]);
        Assert.DoesNotContain(plain, l => l.Say.Contains("New tab") || l.Say.Contains("Type ") || l.Say.Contains("Tell "));
        Assert.Contains(busy, l => l.Say.Contains("New tab"));
        Assert.Contains(busy, l => l.Say.Contains("other monitor"));
        Assert.Contains(busy, l => l.Say.Contains("Tell Claude"));
        Assert.Contains(busy, l => l.Say.Contains("bring up my numbers") && l.Does.Contains("Go to Excel"));
        Assert.DoesNotContain(busy, l => l.Say.Contains("once only"));
        Assert.True(plain.Count <= 6 && busy.Count <= 11);
    }
}

public class BackAskTests
{
    [Theory]
    [InlineData("Take me back.")]
    [InlineData("Take me back to where I was")]
    [InlineData("Go back to where I was.")]
    [InlineData("Go back to the previous window.")]
    [InlineData("Previous window")]
    [InlineData("Switch back.")]
    [InlineData("Okay, take me back please.")]
    public void Back_to_the_window_before(string said) => Assert.Equal(BackKind.Back, BackAsk.Parse(said));

    [Theory]
    [InlineData("Put it back.")]
    [InlineData("Put that back where it was")]
    [InlineData("Move it back.")]
    [InlineData("Undo the move.")]
    public void The_window_as_it_was(string said) => Assert.Equal(BackKind.PutBack, BackAsk.Parse(said));

    [Theory]
    [InlineData("Go back.")]                 // the browser's back
    [InlineData("Undo that.")]               // the app's undo, unless a window was just moved
    [InlineData("Take me back to the hotel after dinner.")]
    [InlineData("Put it back in the fridge.")]
    [InlineData("I'll switch back to the old plan.")]
    [InlineData("Back.")]
    public void Other_things_are_left_alone(string said) => Assert.Equal(BackKind.None, BackAsk.Parse(said));

    [Fact]
    public void Plain_undo_is_told_apart() => Assert.True(BackAsk.IsPlainUndo("Undo that.") && !BackAsk.IsPlainUndo("Undo the move"));
}
