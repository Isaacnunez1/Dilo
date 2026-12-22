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

    /// <summary>A server whose connection drops after a number of bytes, the first few times; it answers a Range request with the rest.</summary>
    private sealed class Flaky(byte[] file, int dropAfter, int drops, bool ranges = true) : HttpMessageHandler
    {
        public int Calls, Resumed;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var from = ranges ? (int)(request.Headers.Range?.Ranges.First().From ?? 0) : 0;
            if (from > 0) Resumed++;
            var rest = file[from..];
            Stream body = Calls <= drops ? new Dropping(rest, dropAfter) : new MemoryStream(rest);
            var response = new HttpResponseMessage(from > 0 ? System.Net.HttpStatusCode.PartialContent : System.Net.HttpStatusCode.OK) { Content = new StreamContent(body) };
            response.Content.Headers.ContentLength = rest.Length;
            return Task.FromResult(response);
        }

        private sealed class Dropping(byte[] data, int after) : MemoryStream(data)
        {
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                if (Position >= after) throw new IOException("The response ended prematurely.");
                return base.ReadAsync(buffer[..(int)Math.Min(buffer.Length, after - Position)], ct);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_dropped_download_is_picked_up_again_by_itself(bool serverResumes)
    {
        var archive = MakeArchive(("m/a.onnx", new string('A', 5000)), ("m/b.txt", "B"));
        var engine = Fake(archive, "a.onnx", "b.txt");
        var flaky = new Flaky(File.ReadAllBytes(archive), dropAfter: 40, drops: 2, ranges: serverResumes);
        var store = new EngineStore(Path.Combine(_dir, "engines"), new HttpClient(flaky)) { RetryWait = TimeSpan.FromMilliseconds(5) };

        await store.InstallAsync(engine);

        Assert.True(store.IsInstalled(engine));
        Assert.Equal(3, flaky.Calls);
        Assert.Equal(serverResumes ? 2 : 0, flaky.Resumed);
    }

    [Fact]
    public async Task A_connection_that_never_recovers_gives_up_and_says_so()
    {
        var archive = MakeArchive(("m/a.onnx", "A"));
        var engine = Fake(archive, "a.onnx");
        var store = new EngineStore(Path.Combine(_dir, "engines"), new HttpClient(new Flaky(File.ReadAllBytes(archive), 10, drops: 99)))
            { RetryWait = TimeSpan.FromMilliseconds(1), Attempts = 3 };
        await Assert.ThrowsAsync<IOException>(() => store.InstallAsync(engine));
        Assert.False(store.IsInstalled(engine));
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "engines"), "*.download"));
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
