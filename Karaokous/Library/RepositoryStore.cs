using System.IO.Compression;

namespace Karaokous;

/// <summary>Imports Mugen catalog archives and stages recordings from a host-connected library.</summary>
/// <param name="settings">Connections, offline mode and storage limit.</param>
/// <param name="client">Optional HTTP client for remote transfers.</param>
internal sealed class RepositoryStore(RepositorySettings settings, HttpClient? client = null)
{
    const long MaxArchive = 512_000_000;
    const long MaxExtracted = 2_000_000_000;
    static readonly HttpClient DefaultClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromMinutes(5)
    };

    readonly SemaphoreSlim transfer = new(1);

    /// <summary>Rejects unsupported addresses before opening a file or HTTP request.</summary>
    /// <param name="address">Absolute local path or server URL.</param>
    static void ValidateSource(string address)
    {
        if (Path.IsPathFullyQualified(address) && !address.Contains("://"))
            return;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var url) || url.UserInfo != "" ||
            url.Scheme != "https" && !(url.IsLoopback && url.Scheme == "http"))
            throw new ArgumentException("Enter an absolute path or HTTPS address");
    }

    /// <summary>Download to a temporary file with a hard byte limit even for chunked responses.</summary>
    /// <param name="address">Local source path or server URL.</param>
    /// <param name="path">New destination file.</param>
    /// <param name="limit">Maximum size in bytes.</param>
    /// <param name="token">Cancels the operation during shutdown.</param>
    /// <returns>Task completing when all bytes have been written.</returns>
    async Task CopyAsync(string address, string path, long limit, CancellationToken token)
    {
        ValidateSource(address);
        using var remote = Path.IsPathFullyQualified(address) ? null :
            await (client ?? DefaultClient).GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token);
        if (remote != null && !remote.IsSuccessStatusCode)
            throw new IOException($"Library returned HTTP {(int)remote.StatusCode}");
        await using var input = remote == null ? File.OpenRead(address) : await remote.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        byte[] buffer = new byte[65536];
        int size;
        while ((size = await input.ReadAsync(buffer, token)) > 0)
        {
            if (output.Length + size > limit)
                throw new IOException("Storage limit reached. Increase the limit or clear cached recordings.");
            await output.WriteAsync(buffer.AsMemory(0, size), token);
        }
    }

    /// <summary>Stages a new catalog and restores the previous one if installation fails.</summary>
    /// <param name="source">Enabled repository to refresh.</param>
    /// <param name="token">Cancels the operation during shutdown.</param>
    /// <returns>Task completing after installation and temporary file cleanup.</returns>
    public async Task UpdateAsync(Repository source, CancellationToken token)
    {
        if (settings.Offline || !source.Enabled)
            throw new InvalidOperationException("Enable the repository and turn off offline mode first");

        Directory.CreateDirectory(source.Folder);
        string temporary = Path.Combine(source.Folder, Guid.NewGuid().ToString("N"));
        string archive = temporary + ".zip";
        string previous = temporary + ".previous";
        try
        {
            await CopyAsync(source.Catalog, archive, MaxArchive, token);
            Extract(archive, temporary, token);
            token.ThrowIfCancellationRequested();
            if (Directory.Exists(source.Root))
                Directory.Move(source.Root, previous);
            try
            {
                Directory.Move(temporary, source.Root);
            }
            catch
            {
                if (Directory.Exists(previous))
                    Directory.Move(previous, source.Root);
                throw;
            }
            if (Directory.Exists(previous))
                Directory.Delete(previous, true);
        }
        finally
        {
            File.Delete(archive);
            if (Directory.Exists(temporary))
                Directory.Delete(temporary, true);
        }
    }

    /// <summary>Extracts recognized manifests, tags and lyrics into a staging directory.</summary>
    /// <remarks>
    /// Only the two final components are used. Repository fonts, scripts and arbitrary ZIP paths are ignored.
    /// </remarks>
    /// <param name="archive">Downloaded ZIP path.</param>
    /// <param name="target">New catalog directory.</param>
    /// <param name="token">Cancels the operation during shutdown.</param>
    static void Extract(string archive, string target, CancellationToken token)
    {
        using var zip = ZipFile.OpenRead(archive);
        long total = 0;
        int charts = 0;
        foreach (var item in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var parts = item.FullName.Split('/');
            if (parts.Length < 2)
                continue;
            string folder = parts[^2], name = parts[^1];
            string? extension = folder switch
            {
                "karaokes" => ".kara.json",
                "tags" => ".tag.json",
                "lyrics" => ".ass",
                _ => null
            };
            if (extension == null || !name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ||
                name.IndexOfAny(['\\', ':']) >= 0)
                continue;
            if (item.Length > 16_000_000 || (total += item.Length) > MaxExtracted)
                throw new InvalidDataException("Repository exceeds the catalog limit");
            string directory = Directory.CreateDirectory(Path.Combine(target, folder)).FullName;
            item.ExtractToFile(Path.Combine(directory, name));
            if (folder == "karaokes")
                charts++;
        }
        if (charts == 0 || !Directory.Exists(Path.Combine(target, "lyrics")))
            throw new InvalidDataException("Expected a Mugen catalog with karaokes and lyrics folders");
    }

    /// <summary>Counts cached files across configured repositories.</summary>
    /// <returns>Total media storage in bytes.</returns>
    public long UsedBytes() => settings.Sources.Where(r => Directory.Exists(r.MediaFolder))
        .SelectMany(r => new DirectoryInfo(r.MediaFolder).EnumerateFiles()).Sum(f => f.Length);

    /// <summary>Clear the repository's recordings regardless of the current browser filters or catalog version.</summary>
    /// <param name="source">Repository whose media cache should be cleared.</param>
    /// <param name="waiting">Original paths to preserve along with any generated mixes.</param>
    /// <param name="token">Cancels the operation during shutdown.</param>
    /// <returns>Task completing after unqueued media have been removed.</returns>
    public async Task ClearRecordingsAsync(Repository source, IEnumerable<string> waiting, CancellationToken token)
    {
        if (!Directory.Exists(source.MediaFolder))
            return;

        await transfer.WaitAsync(token);
        try
        {
            // A queued mix still needs its original video, and Ctrl+B can switch either way.
            var keep = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (string original in waiting)
            {
                keep.Add(original);
                keep.Add(AudioTracks.OffVocalPath(original));
            }
            foreach (string file in Directory.EnumerateFiles(source.MediaFolder))
            {
                token.ThrowIfCancellationRequested();
                if (Charts.IsRecording(file) && !keep.Contains(file))
                    File.Delete(file);
            }
        }
        finally
        {
            transfer.Release();
        }
    }

    /// <summary>Limit transfers to one at a time. Multiple requests for one recording reuse the first copy.</summary>
    /// <param name="song">Selected repository song.</param>
    /// <param name="token">Cancels the operation during shutdown.</param>
    /// <returns>Task completing when the recording is locally available.</returns>
    public async Task PrepareAsync(Song song, CancellationToken token)
    {
        if (song.Available)
            return;
        if (song.OriginalAudio != null)
            throw new IOException("The off-vocal mix is no longer cached. Generate it again from the original song.");
        await transfer.WaitAsync(token);
        try
        {
            if (song.Available)
                return;
            var source = settings.Sources.FirstOrDefault(r => r.Enabled && r.Id == song.Repository);
            if (source?.MediaSource is not { } media || settings.Offline ||
                Path.GetDirectoryName(song.Audio) != source.MediaFolder)
                throw new IOException("Recording unavailable offline or library disconnected");

            string name = Path.GetFileName(song.Audio);
            string address = Path.IsPathFullyQualified(media)
                ? Path.Combine(media, name)
                : media.TrimEnd('/') + "/" + Uri.EscapeDataString(name);
            Directory.CreateDirectory(source.MediaFolder);
            string temp = Path.Combine(source.MediaFolder, Guid.NewGuid().ToString("N") + ".part");
            try
            {
                long remaining = settings.LimitGB * 1_000_000_000L - UsedBytes();
                await CopyAsync(address, temp, remaining, token);
                if (MediaInfo.Probe(temp) is not { Duration: > 0, HasAudio: true })
                    throw new InvalidDataException("Library returned an invalid recording");
                token.ThrowIfCancellationRequested();
                File.Move(temp, song.Audio);
            }
            finally
            {
                File.Delete(temp);
            }
        }
        finally
        {
            transfer.Release();
        }
    }
}
