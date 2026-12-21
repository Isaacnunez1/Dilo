using Dilo.Core.Audio;
using Dilo.Core.Speech;

namespace Dilo.Core.Tests;

/// <summary>
/// The real engines on real speech. Needs the downloaded archives: set DILO_TEST_ARCHIVES to a folder holding
/// silero_vad.onnx and the engines' .tar.bz2 files (CI does; locally the tests are skipped without it).
/// </summary>
[Collection("engines")]
public class RealSpeechTests
{
    private static readonly string? Archives = Environment.GetEnvironmentVariable("DILO_TEST_ARCHIVES");
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private static async Task<(EngineStore Store, string Silero, string Wavs)> Prepare(EngineInfo engine)
    {
        Skip.If(string.IsNullOrEmpty(Archives), "DILO_TEST_ARCHIVES isn't set");
        var archive = Path.Combine(Archives!, Path.GetFileName(new Uri(engine.ArchiveUrl).LocalPath));
        Skip.IfNot(File.Exists(archive), $"{archive} isn't there");
        var store = new EngineStore(Path.Combine(Archives!, "unpacked"));
        await Gate.WaitAsync();
        try { if (!store.IsInstalled(engine)) await store.InstallFromFileAsync(engine, archive); }
        finally { Gate.Release(); }
        return (store, Path.Combine(Archives!, "silero_vad.onnx"), Path.Combine(Archives!, "wavs"));
    }

    /// <summary>LibriSpeech's test sentences, which come with the Whisper downloads (see the workflow).</summary>
    private static float[] Speech(string wavs, string name) => Wav.Read16k(Path.Combine(wavs, name));

    [SkippableTheory]
    [InlineData("parakeet")]
    [InlineData("whisper-base")]
    [InlineData("whisper-tiny")]
    public async Task Hears_a_real_sentence(string id)
    {
        var engine = Engines.Find(id)!;
        var (store, silero, wavs) = await Prepare(engine);
        using var listener = new Listener(silero);
        listener.Use(engine, store.FolderOf(engine));

        // Two seconds of silence on each side, like someone pressing the key and pausing.
        var talk = Speech(wavs, "0.wav");
        var samples = new float[talk.Length + 64000];
        talk.CopyTo(samples, 32000);
        var heard = listener.Hear(samples);

        var words = heard.Text.ToLowerInvariant();
        Assert.Contains("nightfall", words);
        Assert.Contains("yellow lamps", words);
        Assert.True(char.IsUpper(heard.Text[0]), heard.Text);
        Assert.NotNull(heard.Transcription);
        Assert.True(heard.Transcription!.AudioSeconds < samples.Length / 16000.0, "silence should be trimmed");
    }

    [SkippableFact]
    public async Task Silence_and_noise_type_nothing()
    {
        var (store, silero, _) = await Prepare(Engines.WhisperTiny);
        using var listener = new Listener(silero);
        listener.Use(Engines.WhisperTiny, store.FolderOf(Engines.WhisperTiny));
        var rnd = new Random(7);
        var hiss = Enumerable.Range(0, 48000).Select(_ => (float)(rnd.NextDouble() - 0.5) * 0.002f).ToArray();
        Assert.True(listener.Hear(hiss).NobodySpoke);
        Assert.True(listener.Hear(new float[32000]).NobodySpoke);
    }

    [SkippableFact]
    public async Task A_long_talk_is_cut_into_pieces_and_all_of_it_is_heard()
    {
        var (store, silero, wavs) = await Prepare(Engines.WhisperTiny);
        using var listener = new Listener(silero);
        listener.Use(Engines.WhisperTiny, store.FolderOf(Engines.WhisperTiny));
        // About 45 s: three sentences back to back, longer than Whisper takes at once.
        var all = new[] { "1.wav", "0.wav", "1.wav" }.SelectMany(n => Speech(wavs, n)).ToArray();
        var heard = listener.Hear(all);
        var words = heard.Text.ToLowerInvariant();
        Assert.True(heard.Transcription!.Pieces.Count >= 2, $"{heard.Transcription.Pieces.Count} piece(s)");
        Assert.Contains("nightfall", words);
        Assert.Contains("heaven", words);
    }
}

[Collection("engines")]
public class LiveSessionTests
{
    [SkippableFact]
    public async Task Phrases_are_heard_while_still_talking_and_nothing_is_lost()
    {
        var archives = Environment.GetEnvironmentVariable("DILO_TEST_ARCHIVES");
        Skip.If(string.IsNullOrEmpty(archives), "DILO_TEST_ARCHIVES isn't set");
        var engine = Engines.WhisperTiny;
        var store = new EngineStore(Path.Combine(archives!, "unpacked"));
        var archive = Path.Combine(archives!, "sherpa-onnx-whisper-tiny.en.tar.bz2");
        Skip.IfNot(File.Exists(archive));
        if (!store.IsInstalled(engine)) await store.InstallFromFileAsync(engine, archive);
        using var listener = new Listener(Path.Combine(archives!, "silero_vad.onnx"));
        listener.Use(engine, store.FolderOf(engine));

        // Two sentences with a pause between them, fed in 50 ms chunks like a microphone.
        var a = Wav.Read16k(Path.Combine(archives!, "wavs", "0.wav"));
        var b = Wav.Read16k(Path.Combine(archives!, "wavs", "8k.wav"));
        var all = new float[16000].Concat(a).Concat(new float[24000]).Concat(b).Concat(new float[8000]).ToArray();
        using var session = listener.Start();
        for (var i = 0; i < all.Length; i += 800)
            session.Add(all.AsSpan(i, Math.Min(800, all.Length - i)));
        Assert.True(session.HeardSpeech);

        var heard = await session.FinishAsync();
        var words = heard.Text.ToLowerInvariant();
        Assert.Contains("nightfall", words);
        Assert.Contains("apprehension", words);
        Assert.True(heard.Transcription!.Pieces.Count >= 2);
    }

    [SkippableFact]
    public async Task Words_show_while_still_talking()
    {
        var archives = Environment.GetEnvironmentVariable("DILO_TEST_ARCHIVES");
        Skip.If(string.IsNullOrEmpty(archives), "DILO_TEST_ARCHIVES isn't set");
        var store = new EngineStore(Path.Combine(archives!, "unpacked"));
        var archive = Path.Combine(archives!, "sherpa-onnx-whisper-tiny.en.tar.bz2");
        Skip.IfNot(File.Exists(archive));
        if (!store.IsInstalled(Engines.WhisperTiny)) await store.InstallFromFileAsync(Engines.WhisperTiny, archive);
        using var listener = new Listener(Path.Combine(archives!, "silero_vad.onnx"));
        listener.Use(Engines.WhisperTiny, store.FolderOf(Engines.WhisperTiny));

        var a = Wav.Read16k(Path.Combine(archives!, "wavs", "0.wav"));
        var b = Wav.Read16k(Path.Combine(archives!, "wavs", "8k.wav"));
        var all = new float[8000].Concat(a).Concat(new float[24000]).Concat(b).Concat(new float[8000]).ToArray();
        using var session = listener.Start();
        var seen = new List<LiveText>();
        session.Progress += t => { lock (seen) seen.Add(t); };
        for (var i = 0; i < all.Length; i += 800)
        {
            session.Add(all.AsSpan(i, Math.Min(800, all.Length - i)));
            if (i % 8000 == 0)
            {
                session.Peek();
                await Task.Delay(200); // a microphone gives time between chunks (here still faster than talking)
            }
        }
        var heard = await session.FinishAsync();
        lock (seen)
        {
            Assert.Contains(seen, t => t.Partial.Length > 0 && t.Done.Length == 0); // words before the first phrase ended
            Assert.Contains(seen, t => t.Done.ToLowerInvariant().Contains("nightfall")); // the first phrase, while the second went on
        }
        Assert.Contains("apprehension", heard.Text.ToLowerInvariant());
    }

    [SkippableFact]
    public async Task Pressing_and_letting_go_without_talking_types_nothing()
    {
        var archives = Environment.GetEnvironmentVariable("DILO_TEST_ARCHIVES");
        Skip.If(string.IsNullOrEmpty(archives), "DILO_TEST_ARCHIVES isn't set");
        var store = new EngineStore(Path.Combine(archives!, "unpacked"));
        Skip.IfNot(store.IsInstalled(Engines.WhisperTiny));
        using var listener = new Listener(Path.Combine(archives!, "silero_vad.onnx"));
        listener.Use(Engines.WhisperTiny, store.FolderOf(Engines.WhisperTiny));
        using var session = listener.Start();
        session.Add(new float[8000]);
        Assert.True((await session.FinishAsync()).NobodySpoke);
    }
}
