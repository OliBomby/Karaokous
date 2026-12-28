using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Karaokous;

/// <summary>
/// Keeps a small working set of song pictures for the browser and queue. Requests
/// live on the dispatcher. Only file access, decoding and scaling run on workers.
/// </summary>
internal sealed class SongPictures(string theme) : IDisposable
{
    /// <summary>A carousel cover with either a wide photo or a repeating tile for the browser.</summary>
    internal sealed record Picture(Bitmap Cover, double Aspect, Bitmap? Background = null, SKImage? Tile = null);

    readonly record struct Key(string File, int ScreenWidth);

    const int Capacity = 24;
    readonly Dictionary<Key, Picture?> cache = [];
    readonly Dictionary<Key, Task> loading = [];
    readonly HashSet<Key> visible = [];
    readonly SemaphoreSlim slots = new(2);
    int width;
    bool disposed;

    /// <summary>Collect just the images used by this presentation of the menu.</summary>
    public void BeginFrame(int pixelWidth)
    {
        visible.Clear();

        // Avoid decoding the whole carousel for every pixel of a window drag.
        width = pixelWidth > 0 ? (pixelWidth + 127) / 128 * 128 : Canvas.Width;
    }

    /// <summary>Return a cached image immediately or request it for this frame.</summary>
    public Picture? Get(string? file)
    {
        if (file == null)
            return null;

        var key = new Key(file, width);
        visible.Add(key);
        return cache.GetValueOrDefault(key);
    }

    /// <summary>Share pending reads across consecutive selections and refresh the menu once per batch.</summary>
    public Task? LoadVisibleAsync()
    {
        List<Task> pending = [];

        foreach (var key in visible)
        {
            if (cache.ContainsKey(key))
                continue;

            if (!loading.TryGetValue(key, out var task))
                loading[key] = task = LoadAsync(key);

            pending.Add(task);
        }

        return pending.Count == 0 ? null : Task.WhenAll(pending);
    }

    async Task LoadAsync(Key key)
    {
        // Register this task before a cached or very small decode can finish.
        await Task.Yield();
        await slots.WaitAsync();

        try
        {
            // An old sort or a fast scroll can make queued work obsolete.
            if (disposed || !visible.Contains(key))
                return;

            Picture? picture = null;

            try
            {
                picture = await Task.Run(() => Decode(key));
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Skipping artwork {key.File}: {error.Message}");
            }

            if (disposed)
            {
                Release(picture);
                return;
            }

            // A retired visual may still reference its bitmap, so only drop
            // the cache reference on eviction. Never evict a visible request.
            if (cache.Count >= Capacity)
                cache.Remove(cache.Keys.First(k => !visible.Contains(k)));

            cache[key] = picture;
        }
        finally
        {
            loading.Remove(key);
            slots.Release();
        }
    }

    Picture? Decode(Key key)
    {
        using var bitmap = Load(key.File);

        if (bitmap == null)
            return null;

        // Decide how to display the original, before reducing it for the menu.
        bool tile = bitmap.Width <= 512 || bitmap.Width <= bitmap.Height * 1.1;
        double aspect = (double)bitmap.Width / bitmap.Height;
        var cover = ScaledCopy(bitmap, .15 * Math.Max(Canvas.Width, key.ScreenWidth));

        if (!tile)
            return new Picture(cover, aspect, Background: MenuTheme.Copy(bitmap));

        return new Picture(cover, aspect, Tile: CreateTile(bitmap, key.ScreenWidth));
    }

    /// <summary>
    /// Filter large artwork once on the worker. Keeping the texture close to
    /// its displayed size lets the moving sampler pick up even thin edges.
    /// </summary>
    static SKImage CreateTile(SKBitmap source, int screenWidth)
    {
        int width = screenWidth / AlbumTiles.Columns;
        if (source.Width <= width)
            return SKImage.FromBitmap(source);

        int height = Math.Max(1, (int)Math.Round((double)width * source.Height / source.Width));
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        using var tile = source.Resize(new SKSizeI(width, height), sampling);
        tile.SetImmutable();
        return SKImage.FromBitmap(tile);
    }

    SKBitmap? Load(string path)
    {
        if (!path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            return CoverArt.Load(path);

        using var fonts = new ThemeFonts(theme);
        return SvgArt.Render(path, fonts);
    }

    // Linear sampling alone can skip entire lines of detail when projecting
    // large covers. Average successive pairs of pixels before the final draw.
    static Bitmap ScaledCopy(SKBitmap source, double width)
    {
        SKBitmap? reduced = null;

        try
        {
            var current = source;
            while (current.Width >= 2 * width && current.Height >= 2)
            {
                var size = new SKSizeI(current.Width / 2, current.Height / 2);
                var smaller = current.Resize(size, new SKSamplingOptions(SKFilterMode.Linear));

                reduced?.Dispose();
                current = reduced = smaller;
            }

            return MenuTheme.Copy(current);
        }
        finally
        {
            reduced?.Dispose();
        }
    }

    static void Release(Picture? picture)
    {
        picture?.Cover.Dispose();
        picture?.Background?.Dispose();
        picture?.Tile?.Dispose();
    }

    public void Dispose()
    {
        disposed = true;

        foreach (var picture in cache.Values)
            Release(picture);

        cache.Clear();
    }
}
