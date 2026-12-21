using Dilo.Core.Ai;
using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public class CommandsTests
{
    [Theory]
    [InlineData("Scratch that.")]
    [InlineData("scratch that")]
    [InlineData("Delete that, please.")]
    [InlineData("Okay, scratch that.")]
    [InlineData("Scratched that.")]
    public void Scratch_that_is_a_command(string said) => Assert.Equal(CommandKind.ScratchThat, Commands.Parse(said).Kind);

    [Theory]
    [InlineData("Make it more formal.", "Make it more formal")]
    [InlineData("make that shorter", "Make that shorter")]
    [InlineData("Translate it to Spanish.", "Translate it to Spanish")]
    [InlineData("Turn this into a bullet list.", "Turn this into a bullet list")]
    [InlineData("Fix the grammar.", "Fix the grammar")]
    [InlineData("Delete the last sentence.", "Delete the last sentence")]
    [InlineData("Capitalize that.", "Capitalize that")]
    [InlineData("Proofread it.", "Proofread it")]
    [InlineData("Dilo, rewrite that so it sounds friendlier.", "Rewrite that so it sounds friendlier")]
    public void Short_instructions_are_rewrites(string said, string instruction)
    {
        var c = Commands.Parse(said);
        Assert.Equal(CommandKind.Rewrite, c.Kind);
        Assert.Equal(instruction, c.Instruction);
    }

    [Theory]
    [InlineData("Make it happen by Friday and tell the whole team that we are shipping the new version next week.")]
    [InlineData("Let's make it work.")]
    [InlineData("Scratch that idea, we should go with the second one.")]
    [InlineData("I'll delete that file later.")]
    [InlineData("Make")]
    [InlineData("")]
    public void Ordinary_words_are_not_commands(string said) => Assert.Equal(CommandKind.None, Commands.Parse(said).Kind);

    [Theory]
    [InlineData("Press enter.")]
    [InlineData("Enter")]
    [InlineData("Hit enter.")]
    [InlineData("Send it.")]
    [InlineData("Send the message.")]
    [InlineData("Press center.")]
    public void Press_enter_on_its_own_is_a_command(string said) => Assert.Equal(CommandKind.Enter, Commands.Parse(said).Kind);

    [Theory]
    [InlineData("Make it easier to find. Hanser.", "Make it easier to find.")]
    [InlineData("Make it easier to find. Hunter.", "Make it easier to find.")]
    [InlineData("Are you coming? Answer.", "Are you coming?")]
    [InlineData("See you at five. And her.", "See you at five.")]
    [InlineData("See you at five. And, sir.", "See you at five.")]
    [InlineData("See you at five. And so.", "See you at five.")]
    [InlineData("See you at five. Center", "See you at five.")]
    [InlineData("See you at five, hanser.", "See you at five")]
    [InlineData("See you at five, enter.", "See you at five")]
    [InlineData("See you at five, press hanser.", "See you at five")]
    // The same sounds where they're just words.
    [InlineData("I still need an answer.", null)]
    [InlineData("I talked to Hunter.", null)]
    [InlineData("It was Tom, Ana, Hunter.", null)]
    [InlineData("I want a quick, honest, answer.", null)]
    [InlineData("What did you hear? Answer me.", null)]
    [InlineData("Did you ask someone? Hunter?", null)]
    [InlineData("It's done. Under budget.", null)]
    [InlineData("I'm not sure. Another.", null)]
    [InlineData("I'm not sure. Never.", null)]
    [InlineData("He won. Winter.", null)]
    [InlineData("They press the answer.", null)]
    public void A_misheard_enter_counts_only_where_it_makes_sense(string said, string? words) => Assert.Equal(words, Commands.BeforeEnter(said));

    [Theory]
    [InlineData("Hanser.")]
    [InlineData("Hunter")]
    [InlineData("And her.")]
    public void A_misheard_enter_on_its_own_is_enter(string said) => Assert.Equal(CommandKind.Enter, Commands.Parse(said).Kind);

    [Fact]
    public void Your_own_words_are_never_a_misheard_enter()
    {
        Assert.Null(Commands.BeforeEnter("Thanks for the help. Hunter.", ["Hunter"]));
        Assert.Equal(CommandKind.None, Commands.Parse("Hunter.", ["Hunter"]).Kind);
    }

    [Theory]
    [InlineData("See you at five, press enter.", "See you at five")]
    [InlineData("Sounds good. Press enter.", "Sounds good.")]
    [InlineData("On my way hit enter", "On my way")]
    [InlineData("I'll press enter later on.", null)]
    [InlineData("Make it easier to find and use. Enter.", "Make it easier to find and use.")]
    [InlineData("Are you coming? Enter", "Are you coming?")]
    [InlineData("Then you hit the building and enter.", null)]
    [InlineData("Knock first. Enter quietly.", null)]
    [InlineData("Can you send it to Ana?", null)]
    public void Press_enter_at_the_end_types_then_sends(string said, string? words) => Assert.Equal(words, Commands.BeforeEnter(said));

    [Theory]
    [InlineData("Can you send it to Ana?")]
    [InlineData("Enter the room quietly.")]
    public void Sentences_with_send_or_enter_are_just_words_(string said) => Assert.Equal(CommandKind.None, Commands.Parse(said).Kind);

    [Theory]
    [InlineData("Undo that.", CommandKind.Undo)]
    [InlineData("Undo.", CommandKind.Undo)]
    [InlineData("Press tab.", CommandKind.Tab)]
    [InlineData("Tab.", CommandKind.Tab)]
    public void More_commands(string said, CommandKind kind) => Assert.Equal(kind, Commands.Parse(said).Kind);

    [Theory]
    [InlineData("Tab the second column please and send me the file.")]
    public void Sentences_with_send_or_enter_are_just_words(string said) => Assert.Equal(CommandKind.None, Commands.Parse(said).Kind);

    [Theory]
    [InlineData("Hello team. New line. Here's the plan.", "Hello team.\nHere's the plan.")]
    [InlineData("First point. New paragraph. second point.", "First point.\n\nSecond point.")]
    [InlineData("We launched a new line of shoes.", "We launched a new line of shoes.")]
    [InlineData("Thanks, new line, Ana", "Thanks,\nAna")]
    [InlineData("This test of the Dilo app by Noctera. No paragraph.", "This test of the Dilo app by Noctera.\n\n")]
    [InlineData("Hi all. No line. Quick update.", "Hi all.\nQuick update.")]
    [InlineData("Point one. Next paragraph. Point two.", "Point one.\n\nPoint two.")]
    [InlineData("No lines were crossed.", "No lines were crossed.")]
    [InlineData("No. Line them up.", "No. Line them up.")]
    // What a test read-out actually produced: no pause after "new line", and "next line" for "new line".
    [InlineData("This is the second part after the break, new line and this is just one line down.", "This is the second part after the break,\nAnd this is just one line down.")]
    [InlineData("Next line.", "\n")]
    [InlineData("Next slide.", "\n")]
    [InlineData("Next, two lines.", "\n")]
    [InlineData("New paragraph.", "\n\n")]
    [InlineData("The next slide shows the numbers.", "The next slide shows the numbers.")]
    [InlineData("Before Friday's meeting? Next line.", "Before Friday's meeting?\n")]
    [InlineData("Yes, new lines of code were added.", "Yes, new lines of code were added.")]
    [InlineData("Order a new line and a hook.", "Order a new line and a hook.")]
    public void New_line_and_new_paragraph_break_the_text(string said, string typed) => Assert.Equal(typed, Commands.LineBreaks(said));

    [Fact]
    public void Learned_fixes_are_put_in_and_kept_words_are_left()
    {
        var learned = new List<LearnedFix>();
        Learning.Learn(learned, "Anna", "Ana");
        Learning.Learn(learned, "cue three", "Q3");
        Learning.Learn(learned, "dusk.", "dusk"); // a keep: they put the word back
        Assert.Equal(3, learned.Count);
        Assert.True(learned[0].Keep);
        var (text, fixes) = Learning.Apply("Anna said cue three looks good. anna agrees. Annabel too, at dusk.", learned);
        Assert.Equal("Ana said Q3 looks good. Ana agrees. Annabel too, at dusk.", text);
        Assert.Equal(3, fixes.Count);

        Learning.Learn(learned, "anna", "Anne"); // a newer lesson replaces the older one
        Assert.Equal("Anne", learned.Single(f => f.Heard.Equals("anna", StringComparison.OrdinalIgnoreCase)).Use);
        Learning.Learn(learned, "one two three four five", "x"); // too long to be a word
        Assert.Equal(3, learned.Count);
    }

    [Fact]
    public void The_ai_is_told_what_was_learned()
    {
        var m = AiPrompt.Message(new FixRequest("hi", [], Learned: [new LearnedFix("Anna", "Ana"), new LearnedFix("dusk", "dusk")]));
        Assert.Contains("Anna -> Ana", m);
        Assert.Contains("keep them as they are: dusk", m);
        var (t, _) = Polisher.Local("Tell Anna about core bit", ["QoreBit"], [new LearnedFix("Anna", "Ana")]);
        Assert.Equal("Tell Ana about QoreBit", t);
    }

    [Theory]
    [InlineData("hello there", "Rewritten text: Good day.", "Good day.")]
    [InlineData("a", "", null)]
    [InlineData("buy milk, eggs", "- Milk\n- Eggs", "- Milk\n- Eggs")]
    public void Rewrites_are_tidied(string original, string answer, string? expected) => Assert.Equal(expected, AiGuard.AcceptRewrite(original, answer));

    [Theory]
    [InlineData("hello", "Hello", true)]
    [InlineData("meeting?", "Next line.", true)]
    [InlineData("Dear John, ", "Thanks", false)]
    [InlineData("Hi (", "there", false)]
    [InlineData("Done", ".", false)]
    [InlineData("Done", "\nNext", false)]
    [InlineData(null, "Hi", false)]
    public void A_space_goes_in_front_only_when_glued(string? before, string text, bool needed) =>
        Assert.Equal(needed, TextCleanup.NeedsSpaceBefore(before, text));

    [Theory]
    [InlineData("Quick update on the Dilo launch.", "the installer is ready.", "Quick update on the Dilo launch. The installer is ready.")]
    [InlineData("When the installer", "is ready", "When the installer is ready")]
    public void Phrases_join_with_a_capital_after_a_sentence(string a, string b, string joined) =>
        Assert.Equal(joined, Dilo.Core.Ai.LiveDraft.Join(a, b));

    [Theory]
    [InlineData("Answer.", CommandKind.Enter)]
    [InlineData("Term.", CommandKind.Enter)]
    [InlineData("Delete all.", CommandKind.ClearAll)]
    [InlineData("Clear everything, please.", CommandKind.ClearAll)]
    [InlineData("Start over.", CommandKind.ClearAll)]
    [InlineData("I need an answer by Friday.", CommandKind.None)]
    [InlineData("Delete all the old files tomorrow.", CommandKind.None)]
    public void Commands_said_on_their_own_are_caught_even_misheard(string said, CommandKind kind) =>
        Assert.Equal(kind, Commands.Parse(said).Kind);

    [Theory]
    [InlineData("The instruction \"delete all\" means the rewrite should be empty, so there is nothing to return.", null)]
    [InlineData("EMPTY", "")]
    [InlineData("Here is the shorter version: hi", null)]
    [InlineData("Hi Sam, see you Friday.", "Hi Sam, see you Friday.")]
    public void Rewrites_that_talk_about_the_job_are_refused(string answer, string? expected) =>
        Assert.Equal(expected, AiGuard.AcceptRewrite("hi sam see you friday", answer));
}
