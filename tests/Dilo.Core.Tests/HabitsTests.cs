using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public class HabitsTests
{
    [Fact]
    public void Something_seen_once_isnt_a_habit_yet_and_twice_is()
    {
        var habits = new List<Habit>();
        Assert.False(Habits.See(habits, Habits.Screen, "Chrome", "2|max"));
        Assert.Null(Habits.For(habits, Habits.Screen, "chrome"));
        Assert.True(Habits.See(habits, Habits.Screen, "chrome", "2|max")); // this is the time it became one
        Assert.Equal("2|max", Habits.For(habits, Habits.Screen, "Chrome"));
        Assert.False(Habits.See(habits, Habits.Screen, "chrome", "2|max")); // told once, not every time
        Assert.Single(habits);
    }

    [Fact]
    public void One_slip_doesnt_undo_a_habit_but_a_change_of_habit_takes_over()
    {
        var habits = new List<Habit>();
        for (var i = 0; i < 4; i++) Habits.See(habits, Habits.Place, "claude", "app");
        Habits.See(habits, Habits.Place, "claude", "tab:personal");
        Assert.Equal("app", Habits.For(habits, Habits.Place, "claude"));
        for (var i = 0; i < 5; i++) Habits.See(habits, Habits.Place, "claude", "tab:personal");
        Assert.Equal("tab:personal", Habits.For(habits, Habits.Place, "claude"));
    }

    [Fact]
    public void A_correction_counts_double()
    {
        var habits = new List<Habit>();
        Assert.True(Habits.See(habits, Habits.Place, "Claude", "tab:personal", weight: 2));
        Assert.Equal("tab:personal", Habits.For(habits, Habits.Place, "claude"));
    }

    [Fact]
    public void A_phrase_is_kept_as_it_was_said_whatever_the_capitals_and_stops()
    {
        var habits = new List<Habit>();
        Habits.See(habits, Habits.Phrase, "Bring up my numbers sheet.", "Go to Excel.");
        Habits.See(habits, Habits.Phrase, "bring up my numbers sheet", "Go to Excel.");
        Assert.Equal("Go to Excel.", Habits.For(habits, Habits.Phrase, "Bring up, my numbers sheet!"));
        Assert.Equal("“bring up my numbers sheet” means “Go to Excel.”", Habits.Describe(habits[0]));
        Assert.Equal("Chrome windows go to screen 2, full size", Habits.Describe(new Habit(Habits.Screen, "chrome", "2|max", 3)));
        Assert.Equal("“Claude” is the browser tab in your personal account", Habits.Describe(new Habit(Habits.Place, "claude", "tab:personal", 3)));
        Assert.Equal("“Claude” is the app, not the browser tab", Habits.Describe(new Habit(Habits.Place, "claude", "app", 3)));
    }
}
