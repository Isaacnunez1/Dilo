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
    public void History_keeps_the_newest_first_and_at_most_fifty()
    {
        var path = Path.Combine(_dir, "history.json");
        var h = new History(path);
        for (var i = 0; i < 60; i++) h.Add(new Dictation(DateTimeOffset.UtcNow, $"n{i}", "notepad", "parakeet", 1, 0.2));
        var again = new History(path);
        Assert.Equal(History.Max, again.Items.Count);
        Assert.Equal("n59", again.Items[0].Text);
        again.Clear();
        Assert.Empty(new History(path).Items);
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
