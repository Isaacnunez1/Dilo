using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public class PlacesTests
{
    private static readonly IReadOnlyList<AccountName> Two = Places.Accounts([
        ("chrome|Default", "Isaac", "isaac.someone@gmail.com", ""),
        ("chrome|Profile 1", "Noctera", "isaac@noctera.com", ""),
    ]);

    [Fact]
    public void Personal_and_work_are_worked_out_from_the_addresses()
    {
        Assert.Contains("personal", Two[0].Says);
        Assert.DoesNotContain("isaac", Two[0].Says); // both addresses start with it: it would mean either
        Assert.Contains("work", Two[1].Says);
        Assert.Contains("noctera", Two[1].Says);
        // With two home addresses, "personal" would be a guess: only their own names tell them apart.
        var both = Places.Accounts([("a", "Isaac", "one@gmail.com", ""), ("b", "Family", "two@gmail.com", "")]);
        Assert.DoesNotContain("personal", both[0].Says);
        Assert.Contains("family", both[1].Says);
        // A nickname given in Dilo wins, and takes the word from the guess.
        var named = Places.Accounts([("a", "Person 1", "one@gmail.com", "work"), ("b", "Person 2", "me@firm.com", "side")]);
        Assert.Contains("work", named[0].Says);
        Assert.DoesNotContain("work", named[1].Says);
        Assert.Contains("side", named[1].Says);
    }

    [Theory]
    [InlineData("claude", "claude", PlaceKind.Any, null)]
    [InlineData("the claude app", "claude", PlaceKind.App, null)]
    [InlineData("claude desktop", "claude", PlaceKind.App, null)]
    [InlineData("desktop claude", "claude", PlaceKind.App, null)]
    [InlineData("claude in chrome", "claude", PlaceKind.Web, null)]
    [InlineData("claude in the browser", "claude", PlaceKind.Web, null)]
    [InlineData("the claude website", "claude", PlaceKind.Web, null)]
    [InlineData("the claude tab", "claude", PlaceKind.Web, null)]
    [InlineData("claude on the web", "claude", PlaceKind.Web, null)]
    [InlineData("claude in google", "claude", PlaceKind.Web, null)]
    [InlineData("the gmail page", "gmail", PlaceKind.Any, null)]
    [InlineData("my personal claude", "claude", PlaceKind.Web, "chrome|Default")]
    [InlineData("personal gmail", "gmail", PlaceKind.Web, "chrome|Default")]
    [InlineData("gmail in my work account", "gmail", PlaceKind.Web, "chrome|Profile 1")]
    [InlineData("my work gmail", "gmail", PlaceKind.Web, "chrome|Profile 1")]
    [InlineData("claude on my personal account", "claude", PlaceKind.Web, "chrome|Default")]
    [InlineData("claude in my personal chrome", "claude", PlaceKind.Web, "chrome|Default")]
    [InlineData("gmail for noctera", "gmail", PlaceKind.Web, "chrome|Profile 1")]
    [InlineData("the noctera gmail", "gmail", PlaceKind.Web, "chrome|Profile 1")]
    [InlineData("gmail personal", "gmail", PlaceKind.Web, "chrome|Default")]
    [InlineData("my work chrome", "", PlaceKind.Web, "chrome|Profile 1")]
    [InlineData("my personal account", "", PlaceKind.Web, "chrome|Default")]
    [InlineData("work", "", PlaceKind.Web, "chrome|Profile 1")]
    [InlineData("the personal one", "", PlaceKind.Web, "chrome|Default")]
    [InlineData("my work google account", "", PlaceKind.Web, "chrome|Profile 1")]
    [InlineData("chrome", "chrome", PlaceKind.Any, null)]
    [InlineData("google chrome", "google chrome", PlaceKind.Any, null)]
    [InlineData("the dilo app chat", "dilo app chat", PlaceKind.Any, null)]
    [InlineData("file explorer", "file explorer", PlaceKind.Any, null)]
    [InlineData("word", "word", PlaceKind.Any, null)]
    [InlineData("the work order", "order", PlaceKind.Web, "chrome|Profile 1")]
    [InlineData("another window", "another", PlaceKind.Any, null)]
    [InlineData("the other window", "other", PlaceKind.Any, null)]
    public void What_was_named(string said, string name, PlaceKind where, string? account)
    {
        var ask = Places.Parse(said, Two);
        Assert.Equal(name, ask.Name);
        Assert.Equal(where, ask.Where);
        Assert.Equal(account, ask.Account);
        Assert.False(ask.Other);
    }

    [Theory]
    [InlineData("the other claude", "claude")]
    [InlineData("other gmail", "gmail")]
    [InlineData("the claude other one", "claude")]
    public void The_other_one(string said, string name)
    {
        var ask = Places.Parse(said, Two);
        Assert.True(ask.Other);
        Assert.Equal(name, ask.Name);
    }

    [Theory]
    [InlineData("Chrome", "Default")]
    [InlineData("Chrome.UserData.Profile1", "Profile 1")]
    [InlineData("Chrome.UserData.Profile12", "Profile 12")]
    [InlineData("Chrome.dilobrowserae93.Default", "Default")]
    [InlineData("MSEdge.UserData.Profile2", null)]
    [InlineData("", null)]
    [InlineData("Chrome.UserData.GuestProfile", null)]
    public void The_account_of_a_window_is_in_its_id(string id, string? folder) =>
        Assert.Equal(folder, Places.FolderFromAppId(id, ["Default", "Profile 1", "Profile 12"]));

    [Fact]
    public void Without_accounts_the_words_are_just_words()
    {
        Assert.Equal(new PlaceAsk("personal gmail"), Places.Parse("personal gmail", []));
        Assert.Equal(new PlaceAsk("work"), Places.Parse("work"));
    }

    [Theory]
    [InlineData("claude", "Claude", 0)]
    [InlineData("claude", "QoreBit ideas - Claude", 0)]
    [InlineData("gmail", "Inbox (3) - someone@gmail.com - Gmail", 0)]
    [InlineData("youtube", "Some video - YouTube", 0)]
    [InlineData("docs", "Budget - Google Docs", 0)]
    [InlineData("claude", "claude pricing - Google Search", 1)]
    [InlineData("claude", "How Claude compares | Some Blog", 1)]
    [InlineData("claude", "Inbox - Gmail", -1)]
    [InlineData("gmail", "Gmail", 0)]
    [InlineData("dilo app", "Sent to Dilo app: hello", 1)]
    public void A_tab_that_is_the_site_ranks_above_one_that_mentions_it(string name, string title, int rank) => Assert.Equal(rank, Places.TabRank(name, title));
}
