using Dilo.Core.Speech;
using Dilo.Core.Storage;

namespace Dilo.Core.Tests;

public class StorageTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dilo-test-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Settings_round_trip_and_defaults()
    {
        var path = Path.Combine(_dir, "settings.json");
        var fresh = DiloSettings.Load(path);
        Assert.Equal(TalkKey.CtrlWin, fresh.TalkKey);
        Assert.Null(fresh.EngineId);
        Assert.True(fresh.SpaceAfter);

        fresh.TalkKey = TalkKey.RightAlt;
        fresh.EngineId = Engines.Parakeet.Id;
        fresh.Save(path);
        var again = DiloSettings.Load(path);
        Assert.Equal(TalkKey.RightAlt, again.TalkKey);
        Assert.Equal("parakeet", again.EngineId);
        Assert.Contains("\"RightAlt\"", File.ReadAllText(path));
    }

    [Fact]
    public void Damaged_settings_start_fresh_and_are_kept_aside()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ not json");
        Assert.Equal(TalkKey.CtrlWin, DiloSettings.Load(path).TalkKey);
        Assert.True(File.Exists(path + ".broken"));
    }

    [Fact]
    public void History_keeps_the_newest_first_and_at_most_the_max()
    {
        var path = Path.Combine(_dir, "history.json");
        var h = new History(path);
        for (var i = 0; i < History.Max + 10; i++) h.Add(new Dictation(DateTimeOffset.UtcNow, $"n{i}", "notepad", "parakeet", 1, 0.2));
        var again = new History(path);
        Assert.Equal(History.Max, again.Items.Count);
        Assert.Equal($"n{History.Max + 9}", again.Items[0].Text);
        // The ones that no longer fit are archived, not lost.
        Assert.Equal(10, again.Archived.Count);
        Assert.Contains(again.Archived, d => d.Text == "n0");
        again.Clear();
        Assert.Empty(new History(path).Items);
    }

    [Fact]
    public void A_damaged_history_is_kept_aside_and_null_lists_are_put_right()
    {
        var path = Path.Combine(_dir, "history.json");
        File.WriteAllText(path, "[{\"Text\": \"half a fi");
        var h = new History(path);
        Assert.Empty(h.Items);
        h.Add(new Dictation(DateTimeOffset.UtcNow, "new", "notepad", "parakeet", 1, 0.2));
        Assert.Contains("half a fi", File.ReadAllText(path + ".broken"));

        var settings = Path.Combine(_dir, "settings.json");
        File.WriteAllText(settings, "{\"Words\":null,\"Learned\":null}");
        var loaded = DiloSettings.Load(settings);
        Assert.Empty(loaded.Words);
        Assert.Empty(loaded.Learned);
    }

    [Fact]
    public void History_archives_deletes_and_saves_as_text()
    {
        var path = Path.Combine(_dir, "history.json");
        var h = new History(path);
        h.Add(new Dictation(DateTimeOffset.UtcNow.AddMinutes(-2), "first", "notepad", "parakeet", 1, 0.2));
        h.Add(new Dictation(DateTimeOffset.UtcNow.AddMinutes(-1), "second", null, "parakeet", 1, 0.2, Heard: "secund", FixedBy: "Claude"));
        h.Add(new Dictation(DateTimeOffset.UtcNow, "third", null, "parakeet", 1, 0.2));
        var first = h.Items.Single(d => d.Text == "first");
        h.Archive(first.Key);
        h.Delete(h.Items.Single(d => d.Text == "third").Key);

        var again = new History(path);
        Assert.Equal(["second"], again.Items.Select(d => d.Text));
        Assert.Equal("secund", again.Items[0].Heard);
        Assert.Equal(["first"], again.Archived.Select(d => d.Text));

        again.Archive(first.Key, archived: false);
        Assert.Equal(2, again.Items.Count);
        var text = History.ToText(again.Items);
        Assert.True(text.IndexOf("first", StringComparison.Ordinal) < text.IndexOf("second", StringComparison.Ordinal));
        Assert.Contains("notepad", text);

        again.ArchiveAll();
        Assert.Empty(again.Items);
        again.Clear(archived: true);
        Assert.Empty(new History(path).Archived);
    }

    [Fact]
    public void Old_history_files_still_load()
    {
        var path = Path.Combine(_dir, "history.json");
        File.WriteAllText(path, """[{"At":"2026-12-20T10:00:00+00:00","Text":"old one","App":null,"Engine":"parakeet","AudioSeconds":1,"TookSeconds":0.3}]""");
        var h = new History(path);
        Assert.Equal("old one", h.Items.Single().Text);
        h.Archive(h.Items[0].Key);
        Assert.Single(new History(path).Archived);
    }

    [Fact]
    public void Engines_offered_are_english_and_parakeet_is_the_default()
    {
        Assert.Equal(Engines.Parakeet, Engines.Default);
        Assert.DoesNotContain(Engines.WhisperTiny, Engines.Offered);
        Assert.All(Engines.All, e => Assert.StartsWith("https://github.com/k2-fsa/sherpa-onnx/releases/download/", e.ArchiveUrl));
        Assert.All(Engines.All, e => Assert.Equal(64, e.Sha256.Length));
        Assert.Equal("482 MB", Engines.Parakeet.DownloadSize);
    }

    [Fact]
    public void Talk_keys_have_plain_names() => Assert.Equal("Ctrl + Win", DiloSettings.Describe(TalkKey.CtrlWin));
}
