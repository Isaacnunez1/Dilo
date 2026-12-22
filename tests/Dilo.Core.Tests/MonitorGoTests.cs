using Dilo.Core.Text;

namespace Dilo.Core.Tests;

/// <summary>"Go to X on that screen" is going somewhere; "move X to that screen" is moving a window.</summary>
public class MonitorGoTests
{
    [Theory]
    [InlineData("go to chrome on the second monitor", "chrome on the second monitor")]
    [InlineData("switch to chrome on the left screen", "chrome on the left screen")]
    [InlineData("switch over to excel on the big screen", "excel on the big screen")]
    [InlineData("go back to slack on the other monitor", "slack on the other monitor")]
    public void Going_to_something_on_a_screen_is_going(string said, string target)
    {
        var go = Commands.Parse(said, null, false, handsFree: true).Go;
        Assert.Equal(NavKind.Go, go?.Kind);
        Assert.Equal(target, go!.Target);
    }

    [Theory]
    [InlineData("go to the other monitor", "monitor other", null)]
    [InlineData("move it to the other monitor", "monitor other", null)]
    [InlineData("move chrome to the second monitor", "monitor 2", "chrome")]
    [InlineData("send this window to the left screen", "monitor left", null)]
    public void Moving_a_window_is_still_moving(string said, string target, string? of)
    {
        var go = Commands.Parse(said, null, false, handsFree: true).Go;
        Assert.Equal(NavKind.Window, go?.Kind);
        Assert.Equal(target, go!.Target);
        Assert.Equal(of, go.Of);
    }

    [Fact]
    public void A_new_window_is_still_a_new_window_once_the_screen_is_taken_off()
    {
        var go = NavigationParser.Parse("open new chrome window", handsFree: true);
        Assert.Equal(NavKind.Go, go?.Kind);
        Assert.Equal("window", go!.New);
    }
}
