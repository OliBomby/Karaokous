using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Karaokous;

/// <summary>
/// Keeps a small working set of song pictures for the browser and queue. Requests
/// live on the dispatcher. Only file access, decoding and scaling run on workers.
/// </summary>
internal sealed class SongPictures(string theme) : IDisposable
{
    internal sealed record Picture(Bitmap Cover, Bitmap Background, double Aspect, bool Tile);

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
        width = Math.Max(Canvas.Width, (pixelWidth + 255) / 256 * 256);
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
        var cover = ScaledCopy(bitmap, .15 * key.ScreenWidth);
        var background = tile ? ScaledCopy(bitmap, .2 * key.ScreenWidth) : MenuTheme.Copy(bitmap);

        return new Picture(cover, background, (double)bitmap.Width / bitmap.Height, tile);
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
        picture?.Background.Dispose();
    }

    public void Dispose()
    {
        disposed = true;

        foreach (var picture in cache.Values)
            Release(picture);

        cache.Clear();
    }
}
