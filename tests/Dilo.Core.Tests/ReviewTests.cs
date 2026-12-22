using Dilo.Core.Ai;
using Dilo.Core.Text;

namespace Dilo.Core.Tests;

/// <summary>
/// What a full review of the command layer found: ordinary sentences that were taken for commands, and commands in
/// everyday words that were typed. Each test states what should happen.
/// </summary>
public class ReviewTests
{
    private static CommandKind Kind(string heard, bool marks = false, bool handsFree = false) => Commands.Parse(heard, null, marks, handsFree).Kind;
    private static string? After(string text, string said) => DeletePart.Parse(said)!.In(text) is { } cut ? text[..cut.Start] + cut.Left : null;

    // 1. Ordinary sentences that empty the whole box (Ctrl+A, Backspace).
    [Theory]
    [InlineData("Delete the thing.")]
    [InlineData("Delete the box.")]
    public void Ordinary_sentences_are_not_clear_all(string heard) => Assert.NotEqual(CommandKind.ClearAll, Kind(heard));

    // 2. A sentence that ends in "presenter" / "…to press enter" is cut short and sent.
    [Theory]
    [InlineData("He's the presenter.")]
    [InlineData("Who is the presenter?")]
    [InlineData("I'll be the presenter")]
    [InlineData("Don't press enter.")]
    [InlineData("You have to press enter")]
    [InlineData("The arrow hit the center.")]
    [InlineData("You should press under")]
    public void Sentences_are_not_cut_short_and_sent(string heard) => Assert.Null(Commands.BeforeEnter(heard));

    // 4. Short sentences that remove the dictation before them.
    [Theory]
    [InlineData("Cancel it.")]
    public void Ordinary_sentences_are_not_scratch_that(string heard) => Assert.NotEqual(CommandKind.ScratchThat, Kind(heard));

    // 6. "Thank you." said after a pause is dropped (the default engine is Parakeet, not Whisper).
    [Fact]
    public void Thank_you_is_typed()
    {
        Assert.Equal("Thank you.", TextCleanup.Clean("Thank you."));
        Assert.Equal("See you Monday. Thank you.", TextCleanup.Clean(["See you Monday.", "Thank you."]));
    }

    // 7. One correction in the pill rewrites a common word everywhere, for good.
    [Fact]
    public void A_common_word_is_not_learned_as_always_wrong()
    {
        var learned = new List<LearnedFix>();
        Learning.Learn(learned, "to", "two");
        Assert.Equal("I want to go to the store.", Learning.Apply("I want to go to the store.", learned).Text);
    }

    // 9. Sentences about Google, or with "find … in the document", open a search.
    [Theory]
    [InlineData("Google Docs is better than Word.")]
    [InlineData("Google announced a new model today.")]
    [InlineData("Google is down.")]
    [InlineData("Find out what's on this page.")]
    public void Sentences_are_not_searches(string heard) => Assert.Equal(CommandKind.None, Kind(heard));

    // 10. "Go to the store." doesn't start Microsoft Store: only "open …" starts an app while writing, and one word
    // from the middle of a long name isn't that app.
    [Fact]
    public void Only_open_starts_an_app()
    {
        Assert.False(Commands.Parse("Go to the store.").Go!.Opens);
        Assert.False(Commands.Parse("Take me to the airport.").Go?.Opens ?? false);
        Assert.True(Commands.Parse("Open Chrome.").Go!.Opens);
        Assert.Empty(NameMatch.FindApp("work", ["Microsoft Teams (work or school)", "Notepad"]).Indexes);
        Assert.Empty(NameMatch.FindApp("link", ["Phone Link", "Notepad"]).Indexes);
        Assert.Equal([0], NameMatch.FindApp("store", ["Microsoft Store", "Notepad"]).Indexes);
        Assert.Equal([1], NameMatch.FindApp("word", ["WordPad", "Microsoft Word"], exactly: true).Indexes);
    }

    // 11. Talking about a question mark.
    [Theory]
    [InlineData("There's a huge question mark over the deal.")]
    [InlineData("It's a real question mark for me.")]
    [InlineData("Two question marks are too many.")]
    [InlineData("Use question marks sparingly.")]
    [InlineData("Replace every question mark with a period.")]
    [InlineData("Remove that exclamation point.")]
    [InlineData("Too many exclamation points.")]
    [InlineData("That question marked the end of the meeting.")]
    public void Talk_about_a_mark_stays_words(string heard) => Assert.Equal(heard, SpokenMarks.Apply(heard));

    // 12. Two marks in a row.
    [Theory]
    [InlineData("Is this right question mark exclamation point", "Is this right?!")]
    [InlineData("I'm so happy exclamation point exclamation point", "I'm so happy!!")]
    public void Two_marks_in_a_row(string heard, string expected) => Assert.Equal(expected, SpokenMarks.Apply(heard));

    // 13. Lists with "no lines" / "new line" in them.
    [Theory]
    [InlineData("No delays, no lines, no waiting.")]
    [InlineData("It's a new product, new line, new everything.")]
    [InlineData("There was a queue, no line the next day.")]
    public void A_list_is_not_a_line_break(string text) => Assert.Equal(text, Commands.LineBreaks(text));

    // 14. Two breaks in a row.
    [Theory]
    [InlineData("Hello. New line. New line. Bye.", "Hello.\n\nBye.")]
    [InlineData("Hello. New paragraph. New line. Bye.", "Hello.\n\n\nBye.")]
    public void Two_breaks_in_a_row(string text, string expected) => Assert.Equal(expected, Commands.LineBreaks(text));

    // 15. "Delete the word please" deletes the last word instead.
    [Theory]
    [InlineData("Delete the word please.", "Can you please send it.", "Can you send it.")]
    [InlineData("Delete the word now.", "I need it now, not later.", "I need it, not later.")]
    [InlineData("Delete everything after now.", "I need it now, not later.", "I need it now")]
    public void A_named_word_that_is_also_polite(string heard, string text, string expected)
    {
        var part = DeletePart.Parse(heard);
        Assert.NotNull(part);
        var cut = part.In(text);
        Assert.NotNull(cut);
        Assert.Equal(expected, text[..cut.Value.Start] + cut.Value.Left);
    }

    // 16. "Delete the last sentence" stops at "Dr.", "Mr.", "p.m.", "e.g.".
    [Theory]
    [InlineData("See you then. Thanks, Dr. Smith.", "See you then. ")]
    [InlineData("First. I spoke to Mrs. Lee about it.", "First. ")]
    [InlineData("Okay. See you at 5 p.m. tomorrow.", "Okay. ")]
    [InlineData("Fine. Use e.g. the red one.", "Fine. ")]
    public void An_abbreviation_does_not_end_a_sentence(string text, string expected)
    {
        var cut = DeletePart.Parse("Delete the last sentence.")!.In(text);
        Assert.Equal(expected, text[..cut!.Value.Start] + cut.Value.Left);
    }

    // 18. "Click okay" doesn't find the OK button.
    [Theory]
    [InlineData("okay", "OK")]
    [InlineData("ok", "Okay")]
    public void Okay_is_ok(string said, string button) =>
        Assert.Equal([0], NameMatch.Find(said, [new Named(button, "button"), new Named("Cancel", "button")]).Indexes);

    // 19. "Open Chrome" picks "Chrome Remote Desktop" over "Google Chrome".
    [Theory]
    [InlineData("chrome", "Google Chrome", "Chrome Remote Desktop")]
    [InlineData("photoshop", "Adobe Photoshop 2025", "Photoshop Express")]
    public void The_app_meant_is_among_the_matches(string said, string meant, string other) =>
        Assert.Contains(0, NameMatch.FindApp(said, [meant, other]).Indexes);

    // 20. Your own words replace ordinary ones; putting one back ("keep") doesn't stick on this PC.
    [Fact]
    public void Own_words_leave_ordinary_words_alone()
    {
        Assert.Equal("That's a fine idea.", SoundAlike.Apply("That's a fine idea.", ["Afina"]).Text);
        Assert.Equal("a tiny bit of tone", SoundAlike.Apply("a tiny bit of tone", ["Tony"]).Text);
        Assert.Equal("please mark it as done", SoundAlike.Apply("please mark it as done", ["Marc"]).Text);
    }

    [Fact]
    public void A_word_put_back_is_kept()
    {
        var kept = new List<LearnedFix>();
        Learning.Learn(kept, "a fine", "a fine");
        Assert.Equal("That's a fine idea.", Polisher.Local("That's a fine idea.", ["Afina"], kept).Text);
    }

    // 21. An evenly spaced list is cut into crumbs of four instead of a few big areas.
    [Fact]
    public void An_even_list_becomes_a_few_areas()
    {
        var rows = Enumerable.Range(0, 100).Select(i => new Box(20, i * 30, 300, 24)).ToList(); // 6 px apart
        var areas = Areas.Split(rows, 30);
        Assert.InRange(areas.Count, 4, 6);
        Assert.All(areas, a => Assert.InRange(a.Count, 15, 30));
    }

    // 22. Natural ways to say a command that are typed instead.
    [Theory]
    [InlineData("Scroll down some more.")]
    [InlineData("Scroll down three times.")]
    [InlineData("Scroll back up.")]
    [InlineData("Scroll up a page.")]
    [InlineData("Strike that.")]
    [InlineData("Delete that last word.")]
    [InlineData("Delete the last twenty one words.")]
    [InlineData("Close the current tab.")]
    [InlineData("Reopen the closed tab.")]
    [InlineData("Switch back to Chrome.")]
    [InlineData("Left click Send.")]
    public void Natural_commands_are_understood(string heard) => Assert.NotEqual(CommandKind.None, Kind(heard));

    [Theory]
    [InlineData("Switch to the next tab.", NavKind.Keys)]
    [InlineData("Open up a new tab.", NavKind.Keys)]
    [InlineData("Go to the next field.", null)]
    public void Tab_commands_in_other_words(string heard, NavKind? kind)
    {
        var c = Commands.Parse(heard);
        if (kind is null) Assert.Equal(CommandKind.Tab, c.Kind); else Assert.Equal(kind, c.Go?.Kind);
    }

    [Fact]
    public void See_you_then_press_enter_please() => Assert.Equal("See you then.", Commands.BeforeEnter("See you then. Press enter please."));

    // 23. "Press control plus" presses Ctrl alone; "control minus/zero" aren't keys.
    [Fact]
    public void Control_plus_is_two_keys()
    {
        Assert.Equal(2, NavigationParser.Parse("Press control plus.")?.Chord.Count);
        Assert.Equal(NavKind.Keys, NavigationParser.Parse("Press control minus.")?.Kind);
        Assert.Equal(NavKind.Keys, NavigationParser.Parse("Press control zero.")?.Kind);
    }

    // 24. Hands-free "type this is a test" loses "this"; "in" and "out" too.
    [Theory]
    [InlineData("Type this is a test.", "This is a test.")]
    [InlineData("Type in the box.", "In the box.")]
    [InlineData("Type out loud.", "Out loud.")]
    public void Type_keeps_the_first_word(string heard, string typed) =>
        Assert.Equal(typed, NavigationParser.Parse(heard, handsFree: true)?.Target);

    // 25. A dictation that starts with a number gets a capital in the middle; " .NET" and " :)" lose their space.
    [Theory]
    [InlineData("20 people came", "20 people came")]
    [InlineData("5% off today", "5% off today")]
    [InlineData("I use .NET every day", "I use .NET every day")]
    [InlineData("Thanks :)", "Thanks :)")]
    public void Tidy_leaves_these_alone(string text, string expected) => Assert.Equal(expected, TextCleanup.Clean(text));

    // Also: the shortest stretch is cut, not the longest (report, "suspected").
    [Fact]
    public void From_to_takes_the_shortest_stretch()
    {
        var text = "I will call you tomorrow. Actually, tomorrow is bad.";
        var cut = DeletePart.Parse("Delete everything from call to tomorrow.")!.In(text);
        Assert.Equal("I will. Actually, tomorrow is bad.", text[..cut!.Value.Start] + cut.Value.Left);
    }

    [Fact]
    public void The_last_thing_in_a_list_takes_its_comma_with_it() =>
        Assert.Equal("red, blue", After("red, blue, green", "Delete the word green."));

    [Fact]
    public void A_sound_alike_button_is_asked_about_not_clicked()
    {
        var found = NameMatch.Find("discord", [new Named("Discard", "button"), new Named("Cancel", "button")]);
        Assert.Equal([0], found.Indexes);
        Assert.False(found.Sure);
    }

    [Fact]
    public void While_writing_only_a_name_that_starts_that_way_is_clicked()
    {
        var page = new[] { new Named("Do you want the blue one or the red one?", "text"), new Named("Red one", "button") };
        Assert.Equal([1], NameMatch.Find("red one", page, startsOnly: true).Indexes);
        Assert.Empty(NameMatch.Find("road", [new Named("Hit the road Jack", "link")], startsOnly: true).Indexes);
        Assert.True(Commands.Parse("Hit the road.").Go!.Loose);
        Assert.False(Commands.Parse("Click the road.").Go!.Loose);
    }

    [Fact]
    public void A_rewrite_that_is_really_dictation_is_words()
    {
        Assert.True(AiGuard.RewriteIsWords("WORDS"));
        Assert.True(AiGuard.RewriteIsWords(" WORDS.\n"));
        Assert.False(AiGuard.RewriteIsWords("Words fail me."));
        Assert.False(AiGuard.RewriteIsWords(null));
    }

    [Fact]
    public void Pages_of_text_are_never_a_command() =>
        Assert.Equal(CommandKind.None, Commands.Parse("Delete the last paragraph" + new string(' ', 100_000)).Kind);
}
