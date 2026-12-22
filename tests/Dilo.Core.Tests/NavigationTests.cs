using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public sealed class NavigationTests
{
    [Theory]
    [InlineData("Click Send.", NavKind.Click, "send", 1)]
    [InlineData("Click on the sign in button.", NavKind.Click, "sign in button", 1)]
    [InlineData("Clique settings", NavKind.Click, "settings", 1)]
    [InlineData("Press subscribe.", NavKind.Click, "subscribe", 1)]
    [InlineData("Please hit the subscribe button", NavKind.Click, "subscribe button", 1)]
    [InlineData("Click.", NavKind.Click, "", 1)]
    [InlineData("Double click Budget 2026.", NavKind.DoubleClick, "budget 2026", 1)]
    [InlineData("Right-click the desktop file", NavKind.RightClick, "desktop file", 1)]
    [InlineData("Show numbers.", NavKind.ShowNumbers, "", 1)]
    [InlineData("Show links.", NavKind.ShowNumbers, "link", 1)]
    [InlineData("Show the text boxes", NavKind.ShowNumbers, "box", 1)]
    [InlineData("Show all numbers.", NavKind.ShowNumbers, "", 0)]
    [InlineData("Show all the buttons", NavKind.ShowNumbers, "button", 0)]
    [InlineData("Show me the grid", NavKind.ShowGrid, "", 1)]
    [InlineData("Scroll down.", NavKind.Scroll, "down", 6)]
    [InlineData("Scroll up a little.", NavKind.Scroll, "up", 2)]
    [InlineData("Scroll down a lot", NavKind.Scroll, "down", 15)]
    [InlineData("Go to the top of the page.", NavKind.Scroll, "top", 1)]
    [InlineData("Go to Chrome.", NavKind.Go, "chrome", 1)]
    [InlineData("Switch to Google Chrome", NavKind.Go, "google chrome", 1)]
    [InlineData("Open the calculator, please.", NavKind.Go, "calculator", 1)]
    [InlineData("Go on the Dilo app chat.", NavKind.Chat, "dilo app", 1)]
    [InlineData("Open the chat with Ana", NavKind.Chat, "ana", 1)]
    [InlineData("Go to YouTube.com.", NavKind.Site, "youtube.com", 1)]
    [InlineData("Open noctera dot com", NavKind.Site, "noctera.com", 1)]
    [InlineData("Search for blue shoes.", NavKind.Search, "blue shoes", 0)]
    [InlineData("Google Noctera reviews", NavKind.Search, "Noctera reviews", 1)]
    [InlineData("Find Friday on this page", NavKind.Find, "Friday", 1)]
    [InlineData("New tab.", NavKind.Keys, "new tab", 1)]
    [InlineData("Go back.", NavKind.Keys, "back", 1)]
    [InlineData("Press down five times", NavKind.Keys, "down", 5)]
    [InlineData("Press escape.", NavKind.Keys, "escape", 1)]
    [InlineData("Minimize the window.", NavKind.Window, "minimize", 1)]
    [InlineData("Close this window", NavKind.Window, "close", 1)]
    [InlineData("Next window", NavKind.Window, "next", 1)]
    [InlineData("Hands-free.", NavKind.HandsFreeOn, "", 1)]
    [InlineData("Turn off hands-free mode.", NavKind.HandsFreeOff, "", 1)]
    public void Commands_are_understood(string said, NavKind kind, string target, int amount)
    {
        var command = Commands.Parse(said);
        Assert.Equal(CommandKind.Navigate, command.Kind);
        Assert.Equal((kind, target, amount), (command.Go!.Kind, command.Go.Target, command.Go.Amount));
    }

    [Theory]
    [InlineData("I'll click send when you're ready.")]
    [InlineData("Go to the store and pick up some milk and eggs on the way home.")]
    [InlineData("The numbers show a good week.")]
    [InlineData("We should go back and check.")]
    [InlineData("Five.")]
    [InlineData("Copy.")]
    [InlineData("Type hello.")]
    [InlineData("Close.")]
    public void Ordinary_words_stay_words(string said) => Assert.Null(NavigationParser.Parse(said));

    [Fact]
    public void A_chat_and_what_to_type_in_one_breath()
    {
        var go = NavigationParser.Parse("Go on the Dilo app chat and type position that there's this and that. Enter.")!;
        Assert.Equal((NavKind.Chat, "dilo app", "Position that there's this and that.", true), (go.Kind, go.Target, go.ThenType, go.ThenEnter));
        go = NavigationParser.Parse("Go to the Dilo app chat. Type hello Ana", handsFree: true)!;
        Assert.Equal((NavKind.Chat, "Hello Ana", false), (go.Kind, go.ThenType, go.ThenEnter));
    }

    [Theory]
    [InlineData("Type position that there's this and that.", NavKind.Type, "Position that there's this and that.")]
    [InlineData("Start typing.", NavKind.StartTyping, "")]
    [InlineData("Stop typing", NavKind.StopTyping, "")]
    [InlineData("Go to sleep.", NavKind.Sleep, "")]
    [InlineData("Wake up, Dilo.", NavKind.Wake, "")]
    [InlineData("Stop listening.", NavKind.HandsFreeOff, "")]
    [InlineData("Copy.", NavKind.Keys, "copied")]
    public void Hands_free_has_its_own(string said, NavKind kind, string target)
    {
        var go = NavigationParser.Parse(said, handsFree: true)!;
        Assert.Equal((kind, target), (go.Kind, go.Target));
    }

    [Theory]
    [InlineData("Five.", 5, "")]
    [InlineData("Click 23.", 23, "")]
    [InlineData("Click to", 2, "")]
    [InlineData("Twenty-three", 23, "")]
    [InlineData("Right click one hundred and twelve", 112, "right")]
    public void Numbers_count_while_they_are_shown(string said, int number, string how)
    {
        var go = Commands.Parse(said, marksShown: true).Go!;
        Assert.Equal((NavKind.Number, number, how), (go.Kind, go.Amount, go.Target));
    }

    [Theory]
    [InlineData("twenty three", 23)]
    [InlineData("two hundred", 200)]
    [InlineData("five six", null)]
    [InlineData("to", null)]
    [InlineData("banana", null)]
    public void Numbers_as_said(string said, int? n) => Assert.Equal(n, Numbers.Parse(said));

    [Theory]
    [InlineData("Open a new cloud window.", "cloud", "window")]
    [InlineData("Open a new Google window", "google", "window")]
    [InlineData("New Chrome tab.", "chrome", "tab")]
    [InlineData("Open Chrome in a new window", "chrome", "window")]
    [InlineData("Open another window in File Explorer", "file explorer", "window")]
    [InlineData("Go to Chrome", "chrome", null)]
    public void A_new_window_is_not_the_one_already_open(string said, string target, string? fresh)
    {
        var go = NavigationParser.Parse(said)!;
        Assert.Equal((NavKind.Go, target, fresh), (go.Kind, go.Target, go.New));
    }

    [Theory]
    [InlineData("Click the sign me up thing.", CommandKind.Navigate)]
    [InlineData("Open my other one.", CommandKind.Navigate)]
    [InlineData("Open the brightness thing.", CommandKind.Navigate)]
    [InlineData("Delete from. The highlighted cloud to the word execute.", CommandKind.Delete)]
    [InlineData("Delete from the word claude to the word banana.", CommandKind.Delete)]
    public void What_the_apps_own_checks_say_is_read_as_a_command(string said, CommandKind kind) => Assert.Equal(kind, Commands.Parse(said).Kind);

    [Theory]
    [InlineData("COMMAND: click send", "please hit send", "click send")]
    [InlineData("COMMAND: click send", "Click send when you're ready and let me know", null)]
    [InlineData("COMMAND: I can't shorten text from here", "Can you make that a bit shorter?", "Can you make that a bit shorter")]
    public void The_ais_commands_are_checked(string answer, string heard, string? command) =>
        Assert.Equal(command, Dilo.Core.Ai.AiGuard.CommandIn(answer, heard));

    private static readonly Named[] Page =
    [
        new("Send message", "button"), new("Settings", "link"), new("Search", "box"), new("Search", "button"), new("Dilo app", "link"),
        new("Dilo website", "link"), new("Noctera", "link"), new("Help & support", "link"), new("Help & support", "link", OnScreen: false), new("Chapter 5", "link"),
    ];

    [Theory]
    [InlineData("send", new[] { 0 }, true)]
    [InlineData("message", new[] { 0 }, true)]
    [InlineData("search box", new[] { 2 }, true)]
    [InlineData("search", new[] { 2, 3 }, true)]
    [InlineData("dilo app", new[] { 4 }, true)]
    [InlineData("dilo", new[] { 4, 5 }, true)]
    [InlineData("help and support", new[] { 7 }, true)]
    [InlineData("chapter five", new[] { 9 }, true)]
    [InlineData("no terra", new[] { 6 }, false)]
    [InlineData("text box", new[] { 2 }, true)]
    [InlineData("banana", new int[0], false)]
    public void Names_are_found(string said, int[] found, bool sure)
    {
        var m = NameMatch.Find(said, Page);
        Assert.Equal(found, m.Indexes);
        Assert.Equal(sure, m.Sure);
    }
}
