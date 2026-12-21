using System.Formats.Tar;
using System.Security.Cryptography;
using Dilo.Core.Speech;
using ICSharpCode.SharpZipLib.BZip2;

namespace Dilo.Core.Tests;

public class EngineStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dilo-store-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>A .tar.bz2 like the real engine downloads, with the given files inside a top folder.</summary>
    private string MakeArchive(params (string Name, string Text)[] files)
    {
        var path = Path.Combine(_dir, "engine.tar.bz2");
        using (var f = File.Create(path))
        using (var bz = new BZip2OutputStream(f))
        using (var tar = new TarWriter(bz, TarEntryFormat.Pax))
        {
            foreach (var (name, text) in files)
            {
                var entry = new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) };
                tar.WriteEntry(entry);
            }
        }
        return path;
    }

    private static EngineInfo Fake(string archive, params string[] files) => new(
        "fake", "Fake", "", "", EngineKind.Whisper, "https://example.invalid/fake.tar.bz2",
        new FileInfo(archive).Length, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(archive))).ToLowerInvariant(), files);

    [Fact]
    public async Task Unpacks_only_the_named_files_flat_and_marks_ready_last()
    {
        var archive = MakeArchive(("model/a.onnx", "A"), ("model/b.txt", "B"), ("model/test_wavs/0.wav", "W"), ("../../evil.onnx", "X"));
        var engine = Fake(archive, "a.onnx", "b.txt");
        var store = new EngineStore(Path.Combine(_dir, "engines"));
        Assert.False(store.IsInstalled(engine));

        await store.InstallFromFileAsync(engine, archive);

        Assert.True(store.IsInstalled(engine));
        var folder = store.FolderOf(engine);
        Assert.Equal("A", File.ReadAllText(Path.Combine(folder, "a.onnx")));
        Assert.Equal(["a.onnx", "b.txt"], Directory.GetFiles(folder).Select(Path.GetFileName).Where(n => !n!.StartsWith('.')).Order());
        Assert.False(File.Exists(Path.Combine(_dir, "evil.onnx")));
        store.Remove(engine);
        Assert.False(store.IsInstalled(engine));
    }

    [Fact]
    public async Task A_changed_download_is_refused()
    {
        var archive = MakeArchive(("m/a.onnx", "A"));
        var engine = Fake(archive, "a.onnx") with { Sha256 = new string('0', 64) };
        var store = new EngineStore(Path.Combine(_dir, "engines"));
        var e = await Assert.ThrowsAsync<InvalidDataException>(() => store.InstallFromFileAsync(engine, archive));
        Assert.Contains("didn't match", e.Message);
        Assert.False(store.IsInstalled(engine));
    }

    [Fact]
    public async Task A_missing_file_is_reported_and_nothing_counts_as_installed()
    {
        var archive = MakeArchive(("m/a.onnx", "A"));
        var engine = Fake(archive, "a.onnx", "tokens.txt");
        var store = new EngineStore(Path.Combine(_dir, "engines"));
        var e = await Assert.ThrowsAsync<InvalidDataException>(() => store.InstallFromFileAsync(engine, archive));
        Assert.Contains("tokens.txt", e.Message);
        Assert.False(store.IsInstalled(engine));
    }

    [Fact]
    public void Talking_parts_get_air_around_them_and_close_parts_are_joined()
    {
        const int s = 16000;
        var merged = SpeechFinder.Merge([(s * 1, s * 2), (s * 2 + 1000, s * 3), (s * 10, s * 11)], s * 12);
        Assert.Equal(2, merged.Count);
        Assert.Equal(s * 1 - s / 5, merged[0].Start);
        Assert.Equal(s * 3 + s * 3 / 10, merged[0].End);
        Assert.Equal(s * 11 + s * 3 / 10, merged[1].End);
    }
}
