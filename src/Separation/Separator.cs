using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Karaoke;

internal static class Separator
{
    internal static string WorkerPath => Path.Combine(AppContext.BaseDirectory,
        OperatingSystem.IsWindows() ? "karaoke-separate.exe" : "karaoke-separate");

    public static async Task<string> Generate(Song song, bool roformer, Action<string> progress,
        CancellationToken token, bool requireGpu = false)
    {
        if (Path.GetFileNameWithoutExtension(song.Audio).EndsWith("off-vocal", StringComparison.OrdinalIgnoreCase))
        {
            progress("Already off-vocal. No inference needed.");
            return song.Audio;
        }
        string destination = Path.ChangeExtension(song.Audio, "off-vocal.ogg");
        var existing = Media.Mixes(song).FirstOrDefault(m => m != song.Audio && File.Exists(m)
            && Math.Abs(Media.Probe(song.Audio).Duration - Media.Probe(m).Duration) <= 2);
        if (existing != null)
        {
            progress("Reusing existing mix. No inference needed.");
            PublishChart(song, existing);
            return existing;
        }

        progress("Checking model and runtime…");
        var (runtime, weights) = await ModelFiles.Prepare(roformer, requireGpu, token);
        var temp = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var encoded = destination + $".{Guid.NewGuid():N}.ogg";
        try
        {
            await Transcode(["-i", song.Audio, "-vn", "-ar", "44100", "-ac", "2", "-f", "f32le", temp], token);
            progress("Separating vocals…");
            await RunWorker(runtime, weights, roformer, temp, progress, token, requireGpu);

            var level = Loudness.Measure(song.Audio, token);
            await Transcode(["-f", "f32le", "-ar", "44100", "-ac", "2", "-i", temp + ".out",
                "-metadata", $"REPLAYGAIN_TRACK_GAIN={level.Db:F2} dB",
                "-metadata", $"REPLAYGAIN_TRACK_PEAK={level.Peak:F8}",
                "-c:a", "libvorbis", "-q:a", "6", encoded], token);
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

    static async Task Transcode(string[] args, CancellationToken token)
    {
        using var process = Media.Ffmpeg(args);
        using var stop = token.Register(() => Media.Stop(process));
        await process.WaitForExitAsync(token);
        if (process.ExitCode != 0) throw new IOException("FFmpeg could not convert the mix");
    }

    // Keep stdin open for the worker's lifetime. EOF tells it the host has exited.
    static async Task RunWorker(string runtime, string weights, bool roformer, string input,
        Action<string> progress, CancellationToken token, bool requireGpu)
    {
        var info = new ProcessStartInfo(WorkerPath)
        {
            ArgumentList = { roformer ? "roformer" : "mdx", runtime, weights, input, input + ".out" },
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        if (requireGpu) info.ArgumentList.Add("--require-gpu");
        if (OperatingSystem.IsWindows())
            info.Environment["PATH"] = Path.GetDirectoryName(runtime) + Path.PathSeparator + info.Environment["PATH"];

        using var worker = Process.Start(info) ?? throw new IOException("Could not launch the inference worker");
        using var stop = token.Register(() => Media.Stop(worker));
        var errors = worker.StandardError.ReadToEndAsync();
        string status = "Separating vocals";
        while (await worker.StandardOutput.ReadLineAsync(token) is { } line)
        {
            if (line.StartsWith("Backend: ")) status = line;
            progress(line.EndsWith('%') ? $"{status}  {line}" : line);
        }

        await worker.WaitForExitAsync(token);
        var message = (await errors).Trim();
        if (worker.ExitCode != 0)
            throw new InvalidDataException(message.Length > 0 ? message : $"Separator exited with code {worker.ExitCode}");
    }

    static void PublishChart(Song song, string audio)
    {
        if (!song.File.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) return;
        var target = Path.ChangeExtension(song.File, "off-vocal.txt");
        if (File.Exists(target)) return;
        foreach (var path in Directory.EnumerateFiles(Path.GetDirectoryName(song.File)!, "*.txt"))
        {
            if (path == song.File) continue;
            try { if (Charts.Read(path).Song.Audio == audio) return; }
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
        if (!Regex.IsMatch(copy, @"(?im)^#(AUDIO|MP3):")) copy = $"#AUDIO:{relative}\n" + copy;
        using var output = new StreamWriter(new FileStream(target, FileMode.CreateNew));
        output.Write(copy);
    }
}
