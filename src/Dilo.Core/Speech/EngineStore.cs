using System.Formats.Tar;
using System.Security.Cryptography;
using Dilo.Core.Storage;
using ICSharpCode.SharpZipLib.BZip2;

namespace Dilo.Core.Speech;

/// <summary>Download progress: bytes so far of the total, and what's happening.</summary>
public readonly record struct EngineProgress(long Done, long Total, string Stage)
{
    public double Fraction => Total > 0 ? Math.Clamp((double)Done / Total, 0, 1) : 0;
}

/// <summary>
/// Downloads an engine once, checks it is exactly the file expected, and unpacks only the files Dilo uses.
/// An engine counts as installed only after every file is in place (the "ready" mark is written last).
/// </summary>
public sealed class EngineStore
{
    private const string ReadyMark = ".ready";
    private readonly HttpClient _http;

    public string Root { get; }

    public EngineStore(string? root = null, HttpClient? http = null)
    {
        Root = root ?? DiloPaths.Engines;
        _http = http ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan, DefaultRequestHeaders = { { "User-Agent", "Dilo" } } };
    }

    public string FolderOf(EngineInfo e) => Path.Combine(Root, e.Id);

    public bool IsInstalled(EngineInfo e)
    {
        var dir = FolderOf(e);
        return File.Exists(Path.Combine(dir, ReadyMark)) && e.Files.All(f => File.Exists(Path.Combine(dir, f)));
    }

    public IEnumerable<EngineInfo> Installed => Engines.All.Where(IsInstalled);

    public async Task InstallAsync(EngineInfo engine, IProgress<EngineProgress>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Root);
        var archive = Path.Combine(Root, engine.Id + ".download");
        try
        {
            await DownloadAsync(engine, archive, progress, ct);
            progress?.Report(new EngineProgress(engine.ArchiveBytes, engine.ArchiveBytes, "Checking"));
            await VerifyAsync(engine, archive, ct);
            progress?.Report(new EngineProgress(engine.ArchiveBytes, engine.ArchiveBytes, "Unpacking"));
            await Task.Run(() => Unpack(engine, archive, ct), ct);
        }
        finally
        {
            TryDelete(archive);
        }
    }

    /// <summary>Unpacks an archive already on disk (CI and tests use this with a cached download).</summary>
    public async Task InstallFromFileAsync(EngineInfo engine, string archive, CancellationToken ct = default)
    {
        await VerifyAsync(engine, archive, ct);
        await Task.Run(() => Unpack(engine, archive, ct), ct);
    }

    public void Remove(EngineInfo e)
    {
        var dir = FolderOf(e);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    private async Task DownloadAsync(EngineInfo engine, string file, IProgress<EngineProgress>? progress, CancellationToken ct)
    {
        using var response = await _http.GetAsync(engine.ArchiveUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? engine.ArchiveBytes;
        await using var from = await response.Content.ReadAsStreamAsync(ct);
        await using var to = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true);
        var buffer = new byte[1 << 17];
        long done = 0, lastReport = 0;
        int n;
        while ((n = await from.ReadAsync(buffer, ct)) > 0)
        {
            await to.WriteAsync(buffer.AsMemory(0, n), ct);
            done += n;
            if (done - lastReport > 1 << 20) { lastReport = done; progress?.Report(new EngineProgress(done, total, "Downloading")); }
        }
        progress?.Report(new EngineProgress(done, total, "Downloading"));
    }

    private static async Task VerifyAsync(EngineInfo engine, string file, CancellationToken ct)
    {
        var size = new FileInfo(file).Length;
        if (size != engine.ArchiveBytes)
            throw new InvalidDataException($"The {engine.Name} download was incomplete ({size:N0} of {engine.ArchiveBytes:N0} bytes). Try again.");
        await using var s = File.OpenRead(file);
        var sha = Convert.ToHexString(await SHA256.HashDataAsync(s, ct)).ToLowerInvariant();
        if (sha != engine.Sha256)
            throw new InvalidDataException($"The {engine.Name} download didn't match the expected file, so it wasn't used. Try again.");
    }

    private void Unpack(EngineInfo engine, string archive, CancellationToken ct)
    {
        var dir = FolderOf(engine);
        var staging = dir + ".unpacking";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);

        var wanted = new HashSet<string>(engine.Files, StringComparer.Ordinal);
        using (var file = File.OpenRead(archive))
        using (var bz = new BZip2InputStream(file))
        using (var tar = new TarReader(bz))
        {
            while (tar.GetNextEntry() is { } entry)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
                var name = Path.GetFileName(entry.Name);
                // Only the named files, flat in the engine's folder: nothing in the archive can write anywhere else.
                if (!wanted.Remove(name) || entry.DataStream is null) continue;
                using var to = File.Create(Path.Combine(staging, name));
                entry.DataStream.CopyTo(to);
            }
        }
        if (wanted.Count > 0)
            throw new InvalidDataException($"The {engine.Name} download is missing {string.Join(", ", wanted)}.");

        File.WriteAllText(Path.Combine(staging, ReadyMark), DateTimeOffset.UtcNow.ToString("O"));
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.Move(staging, dir);
    }

    private static void TryDelete(string f) { try { if (File.Exists(f)) File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
}
