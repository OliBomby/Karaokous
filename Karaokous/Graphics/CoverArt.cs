using SkiaSharp;

namespace Karaokous;

/// <summary>Loads the song artwork used by the browser and queue.</summary>
internal static class CoverArt
{
    /// <summary>Decodes the available cover for display, handling missing or malformed artwork.</summary>
    public static SKBitmap? Load(string path)
    {
        using var codec = SKCodec.Create(path);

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
