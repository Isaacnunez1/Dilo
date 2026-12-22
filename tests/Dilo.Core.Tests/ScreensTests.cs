using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public class ScreensTests
{
    // A laptop screen in the middle (the main one), a big monitor to its right, and one to its left.
    private static readonly ScreenArea Laptop = new(1, 0, 0, 1920, 1080, 0, 0, 1920, 1040, true);
    private static readonly ScreenArea Big = new(2, 1920, -180, 2560, 1440, 1920, -180, 2560, 1400, false);
    private static readonly ScreenArea Left = new(3, -1920, 0, 1920, 1080, -1920, 0, 1920, 1040, false);

    [Fact]
    public void With_two_screens_the_other_one_is_the_one_the_window_isnt_on()
    {
        ScreenArea[] two = [Laptop, Big];
        Assert.Equal(Big, Screens.Pick(two, Laptop, "other"));
        Assert.Equal(Laptop, Screens.Pick(two, Big, "other"));
        Assert.Equal(Big, Screens.Pick(two, Laptop, "right"));
        Assert.Equal(Laptop, Screens.Pick(two, Big, "left"));
        Assert.Null(Screens.Pick(two, Laptop, "left"));
        Assert.Equal(Big, Screens.Pick(two, Laptop, "2"));
        Assert.Equal(Laptop, Screens.Pick(two, Big, "main"));
        Assert.Null(Screens.Pick(two, Laptop, "main")); // it's there already
        Assert.Null(Screens.Pick(two, Laptop, "1"));
        Assert.Null(Screens.Pick([Laptop], Laptop, "other"));
    }

    [Fact]
    public void With_three_the_other_one_goes_round_and_sides_are_sides()
    {
        ScreenArea[] three = [Laptop, Big, Left];
        Assert.Equal(Big, Screens.Pick(three, Laptop, "other"));
        Assert.Equal(Left, Screens.Pick(three, Big, "other"));
        Assert.Equal(Laptop, Screens.Pick(three, Left, "other"));
        Assert.Equal(Left, Screens.Pick(three, Laptop, "left"));
        Assert.Equal(Laptop, Screens.Pick(three, Big, "left"));
        Assert.Equal(Left, Screens.Pick(three, Laptop, "3"));
    }

    [Fact]
    public void The_window_keeps_its_place_and_share_of_the_screen_and_stays_on_it()
    {
        // The left half of the laptop becomes the left half of the big monitor.
        Assert.Equal((1920, -180, 1280, 1400), Screens.Place((0, 0, 960, 1040), Laptop, Big));
        // A window bigger than the smaller screen is made to fit.
        var back = Screens.Place((1920, -180, 2560, 1400), Big, Laptop);
        Assert.Equal((0, 0, 1920, 1040), back);
        // One that hung off the edge is brought in.
        var hung = Screens.Place((1500, 700, 800, 600), Laptop, Left);
        Assert.True(hung.X >= -1920 && hung.X + hung.Width <= 0 && hung.Y + hung.Height <= 1040);
    }
}
