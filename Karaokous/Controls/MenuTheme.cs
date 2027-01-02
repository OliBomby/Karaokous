using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using System.Globalization;

namespace Karaokous;

/// <summary>
/// Caches theme pictures and shaped text for the lifetime of an Avalonia menu palette.
/// </summary>
/// <param name="name">Theme name used to resolve menu assets.</param>
internal sealed class MenuTheme(string name) : IDisposable
{
    /// <summary>
    /// A rasterized label with its logical advance, height and transparent border for
    /// positioning.
    /// </summary>
    internal sealed record Ink(Bitmap Image, double Advance, double Height, double Padding);

    /// <summary>Allow single-line labels to shrink to half their intended height before truncating.</summary>
    public const double MinLabelScale = .5;

    const long LabelPixelBudget = 12_000_000;

    /// <summary>Identifies a shaped label including optional per-singer styling.</summary>
    /// <param name="Face">Theme text style name.</param>
    /// <param name="Text">Label text before shaping.</param>
    /// <param name="Color">Optional fill override.</param>
    /// <param name="Symbol">Optional mark aligned with the text.</param>
    readonly record struct LabelKey(string Face, string Text, System.Drawing.Color? Color, string? Symbol);

    readonly Typography type = new(name);
    readonly Dictionary<string, Bitmap?> pictures = [];
    readonly Dictionary<LabelKey, (Ink Ink, LinkedListNode<LabelKey> Node)> labels = [];
    readonly LinkedList<LabelKey> usage = [];
    Bitmap? noticeShadow;
    (double Width, bool SingleLine) noticeSize;

    /// <summary>Loads song artwork separately from the theme's permanent pictures.</summary>
    public SongPictures Songs { get; } = new(name);

    long pixels;

    public string Name => name;

    /// <summary>Resolves the text metrics for a named menu element.</summary>
    public Style Style(string face) => type.StyleFor(face);

    /// <summary>Measures word boundaries before creating menu bitmaps.</summary>
    /// <param name="face">Theme text style name.</param>
    /// <param name="text">Label text before shaping.</param>
    /// <param name="width">Available width in theme units.</param>
    /// <returns>Label lines in reading order.</returns>
    public string[] WrapLabel(string face, string text, double width) =>
        type.WrapLabel(text, Style(face), width);

    /// <summary>Uses a cached advance when a plain label is already rendered.</summary>
    /// <param name="face">Theme text style name.</param>
    /// <param name="text">Label text before shaping.</param>
    /// <returns>Width including the stroke in theme units.</returns>
    public double LabelWidth(string face, string text) =>
        labels.TryGetValue(new(face, text, null, null), out var cached)
            ? cached.Ink.Advance : type.LabelWidth(text, Style(face));

    /// <summary>Fit a single line without splitting an accented character or emoji.</summary>
    /// <param name="face">Theme text style name.</param>
    /// <param name="text">Label text before shaping.</param>
    /// <param name="width">Available width in theme units.</param>
    /// <returns>Original label, shortened label with dots, or empty when even the dots cannot fit.</returns>
    public string TruncateLabel(string face, string text, double width)
    {
        if (text.Length == 0 || LabelWidth(face, text) <= width)
            return text;
        if (LabelWidth(face, "...") > width)
            return "";

        var starts = StringInfo.ParseCombiningCharacters(text);
        int low = 0, high = starts.Length;
        while (high - low > 1)
        {
            int mid = (low + high) / 2;
            if (LabelWidth(face, text[..starts[mid]] + "...") <= width)
                low = mid;
            else
                high = mid;
        }

        return text[..starts[low]].TrimEnd() + "...";
    }

    /// <summary>Caches the most recent notice mask across frames.</summary>
    /// <param name="textWidth">Width of the notice text in theme units.</param>
    /// <param name="singleLine">Whether the mask should cover only one line.</param>
    /// <returns>Shared bitmap for the requested notice dimensions.</returns>
    public Bitmap NoticeShadow(double textWidth, bool singleLine = false)
    {
        if (noticeShadow != null && noticeSize == (textWidth, singleLine))
            return noticeShadow;

        using var mask = Shadow.CreateMask(textWidth, singleLine);
        noticeSize = (textWidth, singleLine);
        return noticeShadow = Copy(mask);
    }

    /// <summary>Reuses rendered labels while bounding the cache as the user browses titles.</summary>
    /// <param name="face">Theme text style name.</param>
    /// <param name="text">Label text before shaping.</param>
    /// <param name="textColor">Optional singer color replacing the theme fill.</param>
    /// <param name="symbol">Optional mark preceding a singer's name.</param>
    /// <returns>Cached bitmap and unscaled text metrics.</returns>
    public Ink Label(string face, string text, System.Drawing.Color? textColor = null, string? symbol = null)
    {
        var key = new LabelKey(face, text, textColor, symbol);
        if (labels.TryGetValue(key, out var cached))
        {
            if (cached.Node != usage.Last)
            {
                usage.Remove(cached.Node);
                usage.AddLast(cached.Node);
            }
            return cached.Ink;
        }

        var style = Style(face);
        // Some themes use only the fill to mark selection. Keep the singer's
        // color and underline the focused name instead.
        if (textColor is { } color)
            style = style with { Fill = color, Underline = face == PopupViewModel.Face(true) };
        var run = type.Render(text, style, lyric: false, symbol: symbol);
        using var bitmap = run.Bitmap;
        var ink = new Ink(Copy(bitmap), run.Advance, run.Height, run.Padding);

        // Evict old titles individually so a long artist list can't flush the
        // controls that are still on screen. The scene may still own the bitmap.
        pixels += bitmap.Width * bitmap.Height;
        while (pixels > LabelPixelBudget && usage.First is { } oldest)
        {
            usage.RemoveFirst();
            labels.Remove(oldest.Value, out var entry);
            var size = entry.Ink.Image.PixelSize;
            pixels -= size.Width * size.Height;
        }
        labels.Add(key, (ink, usage.AddLast(key)));
        return ink;
    }

    /// <summary>Resolves theme artwork to a Skia bitmap for further processing.</summary>
    public SKBitmap? Load(string file)
    {
        string? path = Path.IsPathRooted(file) ? file : Assets.Find(name, file);

        if (path == null)
            return null;

        return path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            ? SvgArt.Render(path, type.Fonts) : CoverArt.Load(path);
    }

    /// <summary>Returns a cached Avalonia bitmap for a theme asset or local picture.</summary>
    public Bitmap? Picture(string? file)
    {
        if (file == null)
            return null;
        if (pictures.TryGetValue(file, out var cached))
            return cached;

        using var bitmap = Load(file);

        if (bitmap != null && file is ("songs_bg.svg" or "instrumentmenu_bg.svg"))
            AdjustMask(bitmap);

        return pictures[file] = bitmap == null ? null : Copy(bitmap);
    }

    /// <summary>Converts the theme's mask strength for display with Avalonia's blending.</summary>
    static void AdjustMask(SKBitmap bitmap)
    {
        // These black masks were authored for linear-light blending.
        var data = bitmap.GetPixelSpan();

        for (int i = 3; i < data.Length; i += 4)
            data[i] = (byte)(255 * (1 - Math.Sqrt(1 - data[i] / 255d)));
    }

    /// <summary>Copies Skia pixels into an Avalonia bitmap with independent storage.</summary>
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

    /// <inheritdoc/>
    public void Dispose()
    {
        noticeShadow?.Dispose();

        foreach (var image in pictures.Values)
            image?.Dispose();

        foreach (var entry in labels.Values)
            entry.Ink.Image.Dispose();

        Songs.Dispose();
        type.Dispose();
    }
}
