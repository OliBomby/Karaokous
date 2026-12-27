using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace Karaokous;

// A theme owns individual pictures and shaped runs. Avalonia arranges and
// composites them, including the translucent overlays over a moving video.
internal sealed class MenuTheme(string name) : IDisposable
{
    internal sealed record Ink(Bitmap Image, double Advance, double Height, double Padding);

    readonly Typography type = new(name);
    readonly Dictionary<string, Bitmap?> pictures = [];
    readonly Dictionary<(string, string), Ink> labels = [];
    readonly Queue<string> covers = new();
    long pixels;

    public string Name => name;
    public Style Style(string face) => type.StyleFor(face);

    public Ink Label(string face, string text)
    {
        if (labels.TryGetValue((face, text), out var cached)) return cached;

        var run = type.Render(text, Style(face), lyric: false);
        using var bitmap = run.Bitmap;
        var ink = new Ink(Copy(bitmap), run.Advance, run.Height, run.Padding);

        // Browsing a long song list must not retain every title. The scene
        // graph can still reference a bitmap when it leaves this cache.
        if (pixels > 12_000_000)
        {
            labels.Clear();
            pixels = 0;
        }
        pixels += bitmap.Width * bitmap.Height;
        labels.Add((face, text), ink);
        return ink;
    }

    public SKBitmap? Load(string file)
    {
        string? path = Path.IsPathRooted(file) ? file : Assets.Find(name, file);
        if (path == null) return null;
        return path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            ? MenuArt.Load(path, type.Fonts) : CoverArt.Load(path);
    }

    public Bitmap? Picture(string? file)
    {
        if (file == null) return null;
        if (pictures.TryGetValue(file, out var cached)) return cached;

        using var bitmap = Load(file);
        if (bitmap != null && file is ("songs_bg.svg" or "instrumentmenu_bg.svg")) AdjustMask(bitmap);

        // Browsing usually changes just one edge of the carousel. Keep a
        // small working set, including the covers of upcoming requests.
        if (Path.IsPathRooted(file))
        {
            covers.Enqueue(file);
            if (covers.Count > 20) pictures.Remove(covers.Dequeue());
        }

        return pictures[file] = bitmap == null ? null : Copy(bitmap);
    }

    static void AdjustMask(SKBitmap bitmap)
    {
        // These black masks were authored for linear-light blending.
        var data = bitmap.GetPixelSpan();
        for (int i = 3; i < data.Length; i += 4)
            data[i] = (byte)(255 * (1 - Math.Sqrt(1 - data[i] / 255d)));
    }

    public static Bitmap Copy(SKBitmap image)
    {
        var alpha = image.AlphaType switch
        {
            SKAlphaType.Opaque => AlphaFormat.Opaque,
            SKAlphaType.Unpremul => AlphaFormat.Unpremul,
            _ => AlphaFormat.Premul
        };
        var format = image.ColorType == SKColorType.Rgba8888 ? PixelFormat.Rgba8888 : PixelFormat.Bgra8888;
        return new Bitmap(format, alpha, image.GetPixels(), new PixelSize(image.Width, image.Height),
            new Vector(96, 96), image.RowBytes);
    }

    public void Dispose()
    {
        foreach (var image in pictures.Values) image?.Dispose();
        foreach (var ink in labels.Values) ink.Image.Dispose();
        type.Dispose();
    }
}
