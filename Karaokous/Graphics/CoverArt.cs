using SkiaSharp;

namespace Karaokous;

/// <summary>Loads song artwork for the browser, queue and stage.</summary>
internal static class CoverArt
{
    const int MaxPictureBytes = 16_000_000;

    /// <summary>Read attached pictures without starting a video decoder for every visible audio file.</summary>
    /// <param name="path">Audio file to inspect.</param>
    /// <returns>Front cover or first attached picture, or null if unavailable.</returns>
    public static SKBitmap? FromAudio(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
            var pictures = file.Tag.Pictures;
            var cover = pictures.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover)
                ?? pictures.FirstOrDefault();
            if (cover == null || cover.Data.Count is 0 or > MaxPictureBytes)
                return null;

            using var stream = new MemoryStream(cover.Data.Data, writable: false);
            using var codec = SKCodec.Create(stream);
            return Decode(codec);
        }
        catch (Exception error) when (error is TagLib.UnsupportedFormatException or TagLib.CorruptFileException
            or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Prefer embedded artwork, otherwise take one frame near the video preview point.</summary>
    /// <param name="path">Local audio or video path.</param>
    /// <returns>Decoded artwork or a preview frame, or null when neither is available.</returns>
    public static SKBitmap? FromRecording(string path)
    {
        if (!Charts.IsVideo(path))
            return FromAudio(path);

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
            if (output.Length + size > MaxPictureBytes)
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
    /// <param name="path">Artwork file to read.</param>
    /// <returns>Owned bitmap, or null if the file cannot be decoded.</returns>
    public static SKBitmap? Load(string path)
    {
        using var codec = SKCodec.Create(path);
        return Decode(codec);
    }

    /// <summary>Subsamples artwork to fit the display size limit.</summary>
    /// <param name="codec">Image decoder, or null for an unsupported source.</param>
    /// <returns>Owned bitmap within 1920 by 1200 pixels, or null on decode failure.</returns>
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
