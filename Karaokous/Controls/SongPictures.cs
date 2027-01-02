using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Karaokous;

/// <summary>
/// Keeps a small working set of song pictures for the browser and queue. Requests
/// live on the dispatcher. Only file access, decoding and scaling run on workers.
/// </summary>
/// <param name="theme">Theme name used to resolve artwork.</param>
internal sealed class SongPictures(string theme) : IDisposable
{
    /// <summary>A carousel cover with either a wide photo or a repeating tile for the browser.</summary>
    internal sealed record Picture(Bitmap Cover, double Aspect, Bitmap? Background = null, SKImage? Tile = null);

    /// <summary>Identifies a file at the rounded screen width used to size its cached images.</summary>
    /// <param name="File">Source artwork or recording path.</param>
    /// <param name="ScreenWidth">Target width in physical pixels.</param>
    /// <param name="RecordingStamp">Recording modification time in ticks, or null for a separate image.</param>
    readonly record struct Key(string File, int ScreenWidth, long? RecordingStamp = null);

    const int Capacity = 24;
    readonly Dictionary<Key, Picture?> cache = [];
    readonly Dictionary<Key, Task> loading = [];
    readonly HashSet<Key> visible = [];
    readonly SemaphoreSlim slots = new(2);
    int width;
    bool disposed;

    /// <summary>Collects just the images used by this presentation of the menu.</summary>
    /// <param name="pixelWidth">Viewport width in physical pixels, or zero before the first resize.</param>
    public void BeginFrame(int pixelWidth)
    {
        visible.Clear();

        // Avoid decoding the whole carousel for every pixel of a window drag.
        width = pixelWidth > 0 ? (pixelWidth + 127) / 128 * 128 : Canvas.Width;
    }

    /// <summary>Marks a picture as visible and returns its cached image if available.</summary>
    public Picture? Get(string? file) => TryGet(file, out var picture) ? picture : null;

    /// <summary>Prefer chart artwork, then embedded pictures or a cached repository video frame.</summary>
    /// <param name="song">Selected song and its media paths.</param>
    /// <returns>Cached cover, or null if unavailable or still loading.</returns>
    public Picture? GetCover(Song song)
    {
        if (song.Cover != null || song.Background != null)
            return Get(song.Cover ?? song.Background);

        TryRecording(song, out var picture);
        return picture;
    }

    /// <summary>Requests the best available still image for the browser.</summary>
    /// <param name="song">Current selection, or null for an empty browser.</param>
    /// <param name="picture">Receives the cached artwork, or null if none is available yet.</param>
    /// <returns>False only while a requested image is still loading.</returns>
    public bool TryBackground(Song? song, out Picture? picture)
    {
        if (song == null || song.Background != null || song.Cover != null || song.Video != null)
            return TryGet(song?.Background ?? song?.Cover, out picture);

        return TryRecording(song, out picture);
    }

    /// <summary>Looks for embedded art or a preview frame from a cached repository recording.</summary>
    /// <param name="song">Selected song and its media paths.</param>
    /// <param name="picture">Receives the cached artwork, or null if none is available yet.</param>
    /// <returns>False only while a requested image is still loading.</returns>
    bool TryRecording(Song song, out Picture? picture)
    {
        picture = null;
        string media = song.SourceMedia;
        if (!Charts.IsRecording(media))
            return true;

        bool video = Charts.IsVideo(media);
        if (video && !song.IsRemote)
            return true;

        var recording = new FileInfo(media);
        if (!recording.Exists)
            return true;

        var key = new Key(media, video ? 512 : width, recording.LastWriteTimeUtc.Ticks);
        visible.Add(key);
        return cache.TryGetValue(key, out picture);
    }

    /// <summary>Only a pending decode returns false. Missing files use the normal fallback.</summary>
    public bool TryGet(string? file, out Picture? picture)
    {
        if (file == null)
        {
            picture = null;
            return true;
        }

        var key = new Key(file, width);
        visible.Add(key);

        return cache.TryGetValue(key, out picture);
    }

    /// <summary>Shares pending reads across selections so the menu can refresh once per batch.</summary>
    /// <returns>A task for the visible requests, or null if every picture is already cached.</returns>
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

        // A wide carousel and the queue can together exceed the cache budget.
        // Make room for pending pictures but keep everything still on screen.
        int excess = cache.Count + pending.Count - Capacity;

        if (excess > 0)
            foreach (var key in cache.Keys.Where(key => !visible.Contains(key)).Take(excess).ToArray())
                cache.Remove(key);

        return pending.Count == 0 ? null : Task.WhenAll(pending);
    }

    /// <summary>
    /// Waits for a decode slot and skips requests that have left the screen. Publishes the result on
    /// the dispatcher unless the menu has closed.
    /// </summary>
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

            if (disposed || !visible.Contains(key))
            {
                Release(picture);
                return;
            }

            cache[key] = picture;
        }
        finally
        {
            loading.Remove(key);
            slots.Release();
        }
    }

    /// <summary>
    /// Creates a carousel cover and selects a zooming photo or a repeating tile from the original
    /// dimensions.
    /// </summary>
    /// <param name="key">Requested file revision and target size.</param>
    /// <returns>Decoded cover and background, or null for an unreadable source.</returns>
    Picture? Decode(Key key)
    {
        using var bitmap = key.RecordingStamp == null ? Load(key.File) : CoverArt.FromRecording(key.File);

        if (bitmap == null)
            return null;

        // Decide how to display the original, before reducing it for the menu.
        bool tile = bitmap.Width <= 512 || bitmap.Width <= bitmap.Height * 1.1;
        double aspect = (double)bitmap.Width / bitmap.Height;
        var cover = ScaledCopy(bitmap, .15 * Math.Max(Canvas.Width, key.ScreenWidth));

        if (key.RecordingStamp != null && Charts.IsVideo(key.File))
            return new Picture(cover, aspect);

        if (!tile)
            return new Picture(cover, aspect, Background: MenuTheme.Copy(bitmap));

        return new Picture(cover, aspect, Tile: CreateTile(bitmap, key.ScreenWidth));
    }

    /// <summary>
    /// Filters large artwork once on the worker. Keeping the texture close to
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

    /// <summary>Loads a raster image or renders an SVG with fonts local to this worker.</summary>
    SKBitmap? Load(string path)
    {
        if (!path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            return CoverArt.Load(path);

        using var fonts = new ThemeFonts(theme);

        return SvgArt.Render(path, fonts);
    }

    /// <summary>
    /// Halves large images in stages to preserve fine lines when the carousel projects the cover at
    /// an angle.
    /// </summary>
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

    /// <summary>Disposes the cover and background once the menu no longer needs them.</summary>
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
