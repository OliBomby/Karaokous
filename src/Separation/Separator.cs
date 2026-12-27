using Microsoft.ML.OnnxRuntime;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Karaoke;

internal static class Separator
{
    public static async Task<string> Generate(Song song, bool roformer, Action<string> progress, CancellationToken token)
    {
        if (Path.GetFileNameWithoutExtension(song.Audio).EndsWith("off-vocal", StringComparison.OrdinalIgnoreCase))
            return song.Audio;
        string destination = Path.ChangeExtension(song.Audio, "off-vocal.ogg");
        var existing = Media.Mixes(song).FirstOrDefault(m => m != song.Audio && File.Exists(m)
            && Math.Abs(Media.Probe(song.Audio).Duration - Media.Probe(m).Duration) <= 2);
        if (existing != null)
        {
            PublishChart(song, existing);
            return existing;
        }

        progress("Checking model and runtime…");
        var model = await ModelFiles.Prepare(roformer, token);
        var temp = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var encoded = destination + $".{Guid.NewGuid():N}.ogg";
        try
        {
            await Transcode(["-i", song.Audio, "-vn", "-ar", "44100", "-ac", "2", "-f", "f32le", temp], token);
            progress("Separating vocals…");
            using var options = new SessionOptions { IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount - 1, 1, 12) };
            using var session = new InferenceSession(model, options);
            using (var source = File.OpenRead(temp))
            using (var backing = File.Create(temp + ".out"))
                Separate(new Spectrum(roformer), session, source, backing, progress, token);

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

    // Work in stereo frames. The overlap is crossfaded once, and the final
    // partial window is trimmed back to the exact input length.
    static void Separate(Spectrum model, InferenceSession session, Stream source, Stream output,
        Action<string> progress, CancellationToken token)
    {
        int length = checked((int)(source.Length / 8));
        if (length == 0) throw new InvalidDataException("Empty track");
        int step = model.Samples - 2 * model.Margin - model.Overlap;
        var samples = new float[model.Samples * 2];
        float[] tail = [];
        for (int offset = 0; offset < length; offset += step)
        {
            token.ThrowIfCancellationRequested();
            Array.Clear(samples);
            int start = Math.Max(0, offset - model.Margin);
            int pad = Math.Max(0, model.Margin - offset);
            source.Position = start * 8L;
            var bytes = MemoryMarshal.AsBytes(samples.AsSpan(2 * pad));
            source.ReadExactly(bytes[..(int)Math.Min(bytes.Length, source.Length - source.Position)]);
            if (model.Margin == 0)
                for (int i = length - start; i < model.Samples; i++)
                {
                    int j = Spectrum.Reflect(i, length - start);
                    samples[2 * i] = samples[2 * j];
                    samples[2 * i + 1] = samples[2 * j + 1];
                }
            var body = model.Predict(samples, session, token).AsSpan(2 * model.Margin);
            for (int i = 0; i < tail.Length; i++)
            {
                float fade = (float)(i / 2) / model.Overlap;
                body[i] = tail[i] * (1 - fade) + body[i] * fade;
            }
            int count = Math.Min(step, length - offset);
            if (length - offset <= model.Samples - 2 * model.Margin) count = length - offset;
            output.Write(MemoryMarshal.AsBytes(body[..(2 * count)]));
            progress($"Separating vocals  {(offset + count) * 100L / length}%");
            if (offset + count == length) break;
            tail = body.Slice(2 * step, 2 * model.Overlap).ToArray();
        }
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
