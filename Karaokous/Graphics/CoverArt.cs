using SkiaSharp;

namespace Karaokous;

/// <summary>Loads the song artwork used by the browser and queue.</summary>
internal static class CoverArt
{
    /// <summary>Prefer embedded artwork, otherwise take one frame near the video preview point.</summary>
    public static SKBitmap? FromRecording(string path)
    {
        var info = MediaInfo.Probe(path);
        if (info.CoverStream == null && info.Width == 0)
            return null;

        // Let Skia decode attached pictures directly, including formats absent from bundled FFmpeg.
        string[] frame = info.CoverStream is int index
            ? ["-i", path, "-map", $"0:{index}", "-c:v", "copy"]
            : ["-ss", MediaTools.Seconds(Math.Min(30, info.Duration / 3)), "-i", path, "-map", "0:V:0",
                "-vf", "scale=512:512:force_original_aspect_ratio=decrease", "-c:v", "bmp"];
        using var decoder = MediaTools.Ffmpeg([.. frame, "-frames:v", "1", "-f", "image2pipe", "pipe:1"]);
        using var output = new MemoryStream();
        byte[] buffer = new byte[65536];
        int size;
        while ((size = decoder.StandardOutput.BaseStream.Read(buffer)) != 0)
        {
            if (output.Length + size > 16_000_000)
            {
                MediaTools.Stop(decoder);
                return null;
            }
            output.Write(buffer, 0, size);
        }
        decoder.WaitForExit();
        if (decoder.ExitCode != 0 || output.Length == 0)
            return null;
        output.Position = 0;
        using var codec = SKCodec.Create(output);
        return Decode(codec);
    }

    /// <summary>Decodes the available cover for display, handling missing or malformed artwork.</summary>
    public static SKBitmap? Load(string path)
    {
        using var codec = SKCodec.Create(path);
        return Decode(codec);
    }

    static SKBitmap? Decode(SKCodec? codec)
    {
        if (codec == null)
            return null;

        // Ask the decoder to subsample large covers before allocating the raster.
        var info = codec.Info;
        float scale = Math.Min(1, Math.Min(1920f / info.Width, 1200f / info.Height));
        var size = codec.GetScaledDimensions(scale);
        var image = SKBitmap.Decode(codec, new SKImageInfo(size.Width, size.Height,
            SKColorType.Bgra8888, SKAlphaType.Unpremul));

        if (image == null)
            return null;
        if (size.Width <= 1920 && size.Height <= 1200)
            return image;

        var target = new SKSizeI(Math.Max(1, (int)(info.Width * scale)), Math.Max(1, (int)(info.Height * scale)));

        using (image)
            return image.Resize(target, new SKSamplingOptions(SKFilterMode.Linear));
    }
}
