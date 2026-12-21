namespace Dilo.Core.Speech;

/// <summary>What kind of model an engine is, which decides how sherpa-onnx is set up for it.</summary>
public enum EngineKind { NemoTransducer, Whisper }

/// <summary>
/// A local speech engine Dilo can download once and then run on the PC, with no internet.
/// Files are taken out of the engine's archive by name; the archive is checked against <see cref="Sha256"/> first.
/// </summary>
public sealed record EngineInfo(
    string Id,
    string Name,
    string Tagline,
    string Description,
    EngineKind Kind,
    string ArchiveUrl,
    long ArchiveBytes,
    string Sha256,
    IReadOnlyList<string> Files,
    bool Hidden = false)
{
    /// <summary>"482 MB", for the download button.</summary>
    public string DownloadSize => $"{Math.Round(ArchiveBytes / 1_000_000.0):0} MB";
}

/// <summary>The engines Dilo knows. English only for now.</summary>
public static class Engines
{
    private const string Release = "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/";

    /// <summary>NVIDIA Parakeet TDT 0.6B v2 (CC-BY-4.0), 8-bit. The default: the most accurate English engine that runs well on a normal CPU.</summary>
    public static readonly EngineInfo Parakeet = new(
        "parakeet", "Dilo Sharp", "Most accurate",
        "The most accurate, with punctuation and capitals. Runs on any PC's processor and uses about 1 GB of memory while Dilo runs. Built on Parakeet, an open model by NVIDIA; no NVIDIA graphics card needed.",
        EngineKind.NemoTransducer,
        Release + "sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8.tar.bz2", 482_440_461,
        "6fc4426b54aa549a0019b8a75b8dea59164e71790a37ac56a045ad57f915f714",
        ["encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt"]);

    /// <summary>OpenAI Whisper base.en (MIT), 8-bit. Smaller and lighter, a little less accurate.</summary>
    public static readonly EngineInfo WhisperBase = new(
        "whisper-base", "Dilo Light", "Lighter",
        "A smaller download and lighter on memory, a little less accurate. Good for older or smaller PCs. Built on Whisper, an open model by OpenAI; no OpenAI account needed.",
        EngineKind.Whisper,
        Release + "sherpa-onnx-whisper-base.en.tar.bz2", 208_576_005,
        "475bc7052ce299c007f6d5d5407ba8601f819a2867f6eecee510ed17df581542",
        ["base.en-encoder.int8.onnx", "base.en-decoder.int8.onnx", "base.en-tokens.txt"]);

    /// <summary>Whisper tiny.en: only for quick tests, never offered to people.</summary>
    public static readonly EngineInfo WhisperTiny = new(
        "whisper-tiny", "Whisper Tiny", "Test only", "For tests.",
        EngineKind.Whisper,
        Release + "sherpa-onnx-whisper-tiny.en.tar.bz2", 118_071_777,
        "2bd6cf965c8bb3e068ef9fa2191387ee63a9dfa2a4e37582a8109641c20005dd",
        ["tiny.en-encoder.int8.onnx", "tiny.en-decoder.int8.onnx", "tiny.en-tokens.txt"],
        Hidden: true);

    public static readonly EngineInfo Default = Parakeet;

    public static IReadOnlyList<EngineInfo> All { get; } = [Parakeet, WhisperBase, WhisperTiny];

    /// <summary>The engines people can pick, best first.</summary>
    public static IEnumerable<EngineInfo> Offered => All.Where(e => !e.Hidden);

    public static EngineInfo? Find(string? id) => All.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
}
