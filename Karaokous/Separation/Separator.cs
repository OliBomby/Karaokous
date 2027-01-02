using System.Diagnostics;
using System.Text.RegularExpressions;
using Karaokous.Separation;

namespace Karaokous;

/// <summary>
/// Coordinates off-vocal export, from alternate track discovery through publication of a
/// companion chart.
/// </summary>
internal static class Separator
{
    /// <summary>
    /// Reuses a compatible recording or runs separation and exports a new instrumental beside the
    /// song.
    /// </summary>
    /// <param name="song">Chart and recording from the library.</param>
    /// <param name="roformer">Selects BS-RoFormer when true and MDX-Net otherwise.</param>
    /// <param name="progress">Receives worker status and backend messages.</param>
    /// <param name="token">Stops active downloads, conversion and inference.</param>
    /// <param name="requireGpu">Rejects an inference backend that would fall back to the CPU.</param>
    /// <returns>Path to the reused or newly exported instrumental.</returns>
    public static async Task<string> Generate(Song song, bool roformer, Action<string> progress,
        CancellationToken token, bool requireGpu = false)
    {
        if (AudioTracks.IsAlternate(song.Audio) || Charts.IsOffVocal(song.File))
        {
            progress("Already off-vocal. No inference needed.");
            return song.Audio;
        }

        string destination = AudioTracks.OffVocalPath(song.Audio);
        var existing = AudioTracks.Mixes(song).FirstOrDefault(m => m != song.Audio && File.Exists(m)
            && AudioTracks.HasMatchingDuration(song.Audio, m));

        if (existing != null)
        {
            progress("Reusing existing mix. No inference needed.");
            PublishChart(song, existing);

            return existing;
        }

        progress("Checking model and runtime...");
        var (runtime, weights) = await ModelFiles.Prepare(roformer, requireGpu, token);

        var temp = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var encoded = destination + $".{Guid.NewGuid():N}.ogg";

        try
        {
            await Transcode(["-i", song.Audio, "-vn", "-ar", "44100", "-ac", "2", "-f", "f32le", temp], token);
            progress("Separating vocals...");
            await RunWorker(runtime, weights, roformer, temp, progress, token, requireGpu);

            var level = Loudness.Measure(song.Audio, token);

            Vorbis.Encode(temp + ".out", encoded, level, token);
            token.ThrowIfCancellationRequested();
            File.Move(encoded, destination);
            PublishChart(song, destination);

            return destination;
        }
        finally
        {
            File.Delete(temp);
            File.Delete(temp + ".out");
            File.Delete(encoded);
        }
    }

    /// <summary>Runs the media conversion required by the worker and stops it on cancellation.</summary>
    static async Task Transcode(string[] args, CancellationToken token)
    {
        using var process = MediaTools.Ffmpeg(args);
        using var stop = token.Register(() => MediaTools.Stop(process));
        await process.WaitForExitAsync(token);

        if (process.ExitCode != 0)
            throw new IOException("FFmpeg could not convert the mix");
    }

    /// <summary>
    /// Streams status from the worker and keeps its input open for the lifetime of the
    /// host.
    /// </summary>
    static async Task RunWorker(string runtime, string weights, bool roformer, string input,
        Action<string> progress, CancellationToken token, bool requireGpu)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath ?? throw new IOException("Missing player path"))
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        // The player can also be started as dotnet Karaokous.dll.
        if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(typeof(Program).Assembly.Location);

        info.ArgumentList.Add(SeparationWorker.Command);
        info.ArgumentList.Add(roformer ? "roformer" : "mdx");
        info.ArgumentList.Add(runtime);
        info.ArgumentList.Add(weights);
        info.ArgumentList.Add(input);
        info.ArgumentList.Add(input + ".out");

        if (requireGpu)
            info.ArgumentList.Add("--require-gpu");
        if (OperatingSystem.IsWindows())
            info.Environment["PATH"] = Path.GetDirectoryName(runtime) + Path.PathSeparator + info.Environment["PATH"];

        using var worker = Process.Start(info) ?? throw new IOException("Could not launch the inference worker");
        using var stop = token.Register(() => MediaTools.Stop(worker));
        var errors = worker.StandardError.ReadToEndAsync();
        string status = "Separating vocals";

        while (await worker.StandardOutput.ReadLineAsync(token) is { } line)
        {
            if (line.StartsWith("Backend: "))
                status = line;

            progress(line.EndsWith('%') ? $"{status}  {line}" : line);
        }

        await worker.WaitForExitAsync(token);

        var message = (await errors).Trim();

        if (worker.ExitCode != 0)
            throw new InvalidDataException(message.Length > 0 ? message : $"Separator exited with code {worker.ExitCode}");
    }

    /// <summary>
    /// Publishes an independently selectable local chart without replacing a user's edits.
    /// </summary>
    /// <param name="song">Original chart and metadata.</param>
    /// <param name="audio">Exported off-vocal recording path.</param>
    static void PublishChart(Song song, string audio)
    {
        string extension = Path.GetExtension(song.File);
        if (extension.ToLowerInvariant() is not (".txt" or ".ass" or ".ssa"))
            return;

        string target = Path.ChangeExtension(song.File, "off-vocal" + extension);
        if (File.Exists(target))
            return;

        string? copy = extension.Equals(".txt", StringComparison.OrdinalIgnoreCase)
            ? UltraStarCompanion(song, audio) : Ass.OffVocal(song, audio);
        if (copy == null)
            return;

        using var output = new StreamWriter(new FileStream(target, FileMode.CreateNew));
        output.Write(copy);
    }

    /// <summary>Updates the title and recording reference while preserving the original notes.</summary>
    /// <param name="song">Original UltraStar song.</param>
    /// <param name="audio">Exported off-vocal recording path.</param>
    /// <returns>New chart text, or null if another chart already uses this mix.</returns>
    static string? UltraStarCompanion(Song song, string audio)
    {
        foreach (var path in Directory.EnumerateFiles(Path.GetDirectoryName(song.File)!, "*.txt"))
        {
            if (path == song.File)
                continue;

            try
            {
                if (Charts.Read(path).Song.Audio == audio)
                    return null;
            }
            catch (Exception) { /* Unrelated text files can share this directory. */ }
        }

        string text = Charts.ReadText(song.File);
        string relative = Path.GetRelativePath(Path.GetDirectoryName(song.File)!, audio);
        var copy = Regex.Replace(text, @"(?im)^#(TITLE|AUDIO|MP3|ENCODING):[^\r\n]*", m =>
            m.Groups[1].Value.ToUpperInvariant() switch
            {
                "TITLE" => $"#TITLE:{song.Title} (Off-vocal)",
                "ENCODING" => "#ENCODING:UTF-8",
                _ => $"#{m.Groups[1].Value}:{relative}"
            });

        if (!Regex.IsMatch(copy, @"(?im)^#(AUDIO|MP3):"))
            copy = $"#AUDIO:{relative}\n" + copy;

        return copy;
    }
}
