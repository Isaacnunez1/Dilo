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
        Assert.Equal("", Dictated.Outcome(said, Text));
    }

    // What the person complained of: they say "delete" and read out what should go, and it was typed instead.
    private const string Note = "Hey Sam, I'll meet you at the store tomorrow morning. Can you bring the reports for the Henderson account? ";

    [Theory]
    [InlineData("Delete tomorrow morning.", "Hey Sam, I'll meet you at the store. Can you bring the reports for the Henderson account? ")]
    [InlineData("delete tomorrow morning", "Hey Sam, I'll meet you at the store. Can you bring the reports for the Henderson account? ")]
    [InlineData("Delete. Tomorrow morning.", "Hey Sam, I'll meet you at the store. Can you bring the reports for the Henderson account? ")] // a pause after "delete"
    [InlineData("Delete, tomorrow, morning", "Hey Sam, I'll meet you at the store. Can you bring the reports for the Henderson account? ")]
    [InlineData("No, delete tomorrow morning.", "Hey Sam, I'll meet you at the store. Can you bring the reports for the Henderson account? ")]
    [InlineData("Oops, delete tomorrow morning", "Hey Sam, I'll meet you at the store. Can you bring the reports for the Henderson account? ")]
    [InlineData("Remove tomorrow morning", "Hey Sam, I'll meet you at the store. Can you bring the reports for the Henderson account? ")]
    [InlineData("Take out tomorrow morning", "Hey Sam, I'll meet you at the store. Can you bring the reports for the Henderson account? ")]
    [InlineData("Get rid of tomorrow morning please", "Hey Sam, I'll meet you at the store. Can you bring the reports for the Henderson account? ")]
    [InlineData("Erase tomorrow morning", "Hey Sam, I'll meet you at the store. Can you bring the reports for the Henderson account? ")]
    [InlineData("Delete tomorrow", "Hey Sam, I'll meet you at the store morning. Can you bring the reports for the Henderson account? ")]
    [InlineData("Delete at the store tomorrow morning.", "Hey Sam, I'll meet you. Can you bring the reports for the Henderson account? ")]
    [InlineData("Delete the Henderson account", "Hey Sam, I'll meet you at the store tomorrow morning. Can you bring the reports for? ")]
    [InlineData("Delete for the Henderson account.", "Hey Sam, I'll meet you at the store tomorrow morning. Can you bring the reports? ")]
    [InlineData("Delete can you bring the reports for the Henderson account", "Hey Sam, I'll meet you at the store tomorrow morning. ")]
    [InlineData("Delete hey Sam", "I'll meet you at the store tomorrow morning. Can you bring the reports for the Henderson account? ")]
    [InlineData("Delete tomorrow morning from that sentence", "Hey Sam, I'll meet you at the store. Can you bring the reports for the Henderson account? ")]
    // Read out again, the words rarely come back letter for letter.
    [InlineData("Delete tomorow mourning", "Hey Sam, I'll meet you at the store. Can you bring the reports for the Henderson account? ")]
    [InlineData("Delete the hand her son account", "Hey Sam, I'll meet you at the store tomorrow morning. Can you bring the reports for? ")]
    [InlineData("Delete the Anderson account", "Hey Sam, I'll meet you at the store tomorrow morning. Can you bring the reports for? ")]
    [InlineData("Delete bring the report", "Hey Sam, I'll meet you at the store tomorrow morning. Can you for the Henderson account? ")]
    [InlineData("Delete meat you at the store", "Hey Sam, I'll tomorrow morning. Can you bring the reports for the Henderson account? ")]
    [InlineData("Delete I'll meet you at the door tomorrow morning", "Hey Sam. Can you bring the reports for the Henderson account? ")]
    // The sentence that has it.
    [InlineData("Delete the part about the reports", "Hey Sam, I'll meet you at the store tomorrow morning. ")]
    [InlineData("Delete the sentence about the store.", "Can you bring the reports for the Henderson account? ")]
    [InlineData("Delete the sentence with Henderson in it", "Hey Sam, I'll meet you at the store tomorrow morning. ")]
    [InlineData("Remove the bit where I talk about the store", "Can you bring the reports for the Henderson account? ")]
    [InlineData("Delete the line that starts with hey Sam", "")]
    // Putting it right in one go.
    [InlineData("Change Sam to Samantha", "Hey Samantha, I'll meet you at the store tomorrow morning. Can you bring the reports for the Henderson account? ")]
    [InlineData("I said Anderson, not Henderson.", "Hey Sam, I'll meet you at the store tomorrow morning. Can you bring the reports for the Anderson account? ")]
    [InlineData("No, I meant Tuesday, not tomorrow", "Hey Sam, I'll meet you at the store Tuesday morning. Can you bring the reports for the Henderson account? ")]
    [InlineData("It should be the office, not the store", "Hey Sam, I'll meet you at the office tomorrow morning. Can you bring the reports for the Henderson account? ")]
    [InlineData("Say files instead of reports", "Hey Sam, I'll meet you at the store tomorrow morning. Can you bring the files for the Henderson account? ")]
    public void Saying_delete_and_the_words_takes_them_out(string said, string left) => Assert.Equal(left, Dictated.After(said, Note));

    [Fact]
    public void Of_two_places_it_takes_the_one_just_written()
    {
        const string twice = "Send the report to Dana. Then send the report to Lee. ";
        Assert.Equal("Send the report to Dana. Then send to Lee. ", Dictated.After("Delete the report", twice));
        // With the cursor after the first sentence, the one before the cursor.
        Assert.Equal("Send to Dana. Then send the report to Lee. ", Dictated.After("Delete the report", "Send the report to Dana.", " Then send the report to Lee. "));
        // Words that only stand after the cursor are found there.
        Assert.Equal("Send the report to Dana. Then send the report. ", Dictated.After("Delete to Lee", "Send the report to Dana.", " Then send the report to Lee. "));
    }

    [Fact]
    public void The_words_as_said_come_before_words_that_only_read_like_them()
    {
        // "The Anderson account" stands after the cursor as said; before it there's only something like it.
        Assert.Equal("Call about the Henderson account. Then close.",
            Dictated.After("Delete the Anderson account", "Call about the Henderson account.", " Then close the Anderson account."));
        // With nothing as said anywhere, what reads like it goes.
        Assert.Equal("Call about. Then close.", Dictated.After("Delete the Anderson account", "Call about the Henderson account.", " Then close."));
    }

    [Theory]
    // Sentences that start like it and name nothing that's here are still typed.
    [InlineData("Delete the file from the server before you leave.", "")]
    [InlineData("Remove the old entries and restart the service.", "")]
    [InlineData("Take out the trash.", "")]
    [InlineData("Remove your shoes.", "")]
    [InlineData("Get rid of that old couch.", "")]
    [InlineData("Delete the last sentence, it doesn't add anything and nobody will miss it.", "")]
    [InlineData("The lead singer was great.", "")]
    [InlineData("Change the meeting to Tuesday.", "")]
    [InlineData("Update Sam with the numbers.", "")]
    // A few words after "delete" while there's text to delete from: not typed, and the pill offers to.
    [InlineData("Delete next week.", "Offer")]
    [InlineData("Delete my number.", "Offer")]
    [InlineData("Erase the board.", "Offer")]
    // Nearly something that's there, or a part described: a command that missed, said in the pill.
    [InlineData("Delete the Henderson invoice.", "Delete")]
    [InlineData("Delete the part about the budget.", "Delete")]
    [InlineData("Delete the last nine sentences.", "Delete")]
    public void What_is_not_there_is_not_deleted(string said, string outcome)
    {
        Assert.Null(Dictated.After(said, Note));
        Assert.Equal(outcome, Dictated.Outcome(said, Note));
        // With nothing written yet there's nothing to correct: it's words.
        if (outcome == "Offer") Assert.Equal("", Dictated.Outcome(said, ""));
    }

    [Theory]
    // Words that are there, in a sentence that says more: the whole of what follows "delete" has to be there.
    [InlineData("Delete the reports for the Henderson account from the shared drive.")]
    [InlineData("Remove Sam from the list.")]
    [InlineData("Delete the store's old phone number.")]
    [InlineData("Take out the reports and the receipts.")]
    public void A_sentence_that_mentions_some_of_the_words_deletes_nothing(string said) => Assert.Null(Dictated.After(said, Note));

    [Fact]
    public void Delete_alone_is_the_last_thing_said()
    {
        Assert.Equal(CommandKind.ScratchThat, Commands.Parse("Delete.").Kind);
        Assert.Equal(CommandKind.ScratchThat, Commands.Parse("delete").Kind);
        // Not from a microphone that's always open.
        Assert.NotEqual(CommandKind.ScratchThat, Commands.Parse("Delete.", handsFree: true).Kind);
    }

    [Fact]
    public void A_long_text_is_searched_quickly()
    {
        var text = string.Concat(Enumerable.Repeat(Note, 400));
        var part = DeletePart.Parse("Delete the hand her son account", bare: true)!;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.NotNull(part.Remove(text));
        Assert.Null(DeletePart.Parse("Delete the quarterly budget forecast spreadsheet", bare: true)!.Remove(text));
        Assert.True(watch.ElapsedMilliseconds < 1500, $"{watch.ElapsedMilliseconds} ms");
    }
}
