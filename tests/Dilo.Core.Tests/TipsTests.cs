using Dilo.Core.Storage;
using Dilo.Core.Text;

namespace Dilo.Core.Tests;

public class TipsTests
{
    private static Tip? Next(int dictations, int commands, int snippets = 0, string[]? seen = null, string lastDay = "", bool afterCommand = false) =>
        Tips.Next(dictations, commands, snippets, seen ?? [], lastDay, "2026-12-23", "Ctrl + Win", "Alt + Win", afterCommand);

    [Fact]
    public void Nothing_for_someone_who_just_started() => Assert.Null(Next(2, 0));

    [Fact]
    public void Someone_who_only_dictates_hears_about_commands_with_their_own_key()
    {
        var tip = Next(5, 0);
        Assert.Equal("commands", tip?.Id);
        Assert.Contains("Alt + Win", tip!.Text);
    }

    [Fact]
    public void Not_about_what_they_already_use()
    {
        Assert.Null(Next(5, 3));
        Assert.Null(Next(30, 3, snippets: 2, seen: ["fix"]));
    }

    [Fact]
    public void Each_tip_once_and_one_a_day()
    {
        Assert.Null(Next(8, 0, seen: ["commands"]));
        Assert.Null(Next(5, 0, lastDay: "2026-12-23"));
        Assert.Equal("commands", Next(5, 0, lastDay: "2026-12-22")?.Id);
    }

    [Fact]
    public void A_tip_about_commands_comes_after_a_command_and_one_about_writing_after_writing()
    {
        Assert.Equal("more", Next(50, 4, snippets: 1, afterCommand: true)?.Id);
        Assert.Equal("back", Next(50, 12, snippets: 1, seen: ["more"], afterCommand: true)?.Id);
        // How to take out what came out wrong comes first: it's what a new person runs into first.
        Assert.Equal("fix", Next(10, 4)?.Id);
        Assert.NotEqual("fix", Next(10, 4, afterCommand: true)?.Id);
        Assert.Equal("phrases", Next(25, 4, seen: ["fix"])?.Id);
        Assert.Equal("edit", Next(40, 4, snippets: 1, seen: ["fix"])?.Id);
        Assert.Null(Next(40, 20, snippets: 1, seen: ["fix", "edit"]));
    }

    [Fact]
    public void Every_tip_fits_in_the_pill()
    {
        foreach (var tip in new[] { Next(5, 0), Next(50, 4, 1, afterCommand: true), Next(50, 12, 1, ["more"], afterCommand: true), Next(10, 4), Next(25, 4, 0, ["fix"]), Next(40, 4, 1, ["fix"]) })
        {
            Assert.NotNull(tip);
            Assert.InRange(tip!.Text.Length, 20, 150);
            Assert.StartsWith("Tip: ", tip.Text);
        }
    }

    [Fact]
    public void The_tally_counts_dictations_and_commands_over_all_days()
    {
        var path = Path.Combine(Path.GetTempPath(), "dilo-tally-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var tally = new Tally(path);
            tally.AddDictation(10, 5, when: new DateTime(2026, 12, 20));
            tally.AddDictation(4, 2, when: new DateTime(2026, 12, 22));
            tally.AddCommand(new DateTime(2026, 12, 22));
            Assert.Equal((2, 1), tally.Counts());
            Assert.Equal((2, 1), new Tally(path).Counts());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Settings_keep_which_tips_were_shown()
    {
        var path = Path.Combine(Path.GetTempPath(), "dilo-settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var s = new DiloSettings { TipDay = "2026-12-23" };
            s.TipsSeen.Add("commands");
            s.Save(path);
            var back = DiloSettings.Load(path);
            Assert.Equal(["commands"], back.TipsSeen);
            Assert.Equal("2026-12-23", back.TipDay);
            Assert.True(back.Tips);
            // A choice this version doesn't know (from a newer Dilo) doesn't throw the file away.
            var json = File.ReadAllText(path);
            var place = System.Text.RegularExpressions.Regex.Match(json, "\"[Pp]illPlace\":\\s*\"\\w+\"");
            Assert.True(place.Success, json[..Math.Min(300, json.Length)]);
            File.WriteAllText(path, json.Replace(place.Value, place.Value[..place.Value.IndexOf(':')] + ": \"SomewhereNew\""));
            var lenient = DiloSettings.Load(path);
            Assert.Equal(["commands"], lenient.TipsSeen);
            Assert.Equal(default, lenient.PillPlace);
            Assert.False(File.Exists(path + ".broken"));
        }
        finally { File.Delete(path); File.Delete(path + ".broken"); }
    }
}
