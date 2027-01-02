using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace Karaokous;

/// <summary>Draw a sample through the stage renderer so every setting uses its real metrics.</summary>
internal sealed class LyricSample : IDisposable
{
    /// <summary>Length of the repeating preview in seconds.</summary>
    public const double Duration = 10;

    static readonly Phrase Example = new([
        new Syllable(0, 1, "明日")
        {
            Reading = [new(0, .3, "あ"), new(.3, .7, "し"), new(.7, 1, "た")],
        },
        new(1, 2, " の"), new(2, 3, " 空")
    ])
    {
        Romanization = [new(0, .3, "A"), new(.3, .7, "shi"), new(.7, 1, "ta"), new(1, 2, " no"), new(2, 3, " sora")]
    };

    // Only the second singer has a chart symbol, so the preview shows the
    // difference between chart-only symbols and filling the gaps.
    static readonly Phrase Chorus = new([new(4.1, 5, "Together")]) { Shared = true };
    static readonly Part[] Voices = [
        new("P1", [
            Example, Chorus,
            new([new(7, 7.5, "Here"), new(7.5, 8, " we"), new(8, 9.5, " go")])
        ]) { Color = "#FFAA66" },
        new("P2", [
            new([new(3, 3.3, "One", Bold: true), new(3.3, 3.6, " two", Italic: true), new(3.6, 4, " three", Underline: true)])
                { SingerSymbols = "♦" },
            Chorus,
            new([new(8, 8.5, "Here"), new(8.5, 9, " we"), new(9, Duration, " go")]) { SingerSymbols = "♦" }
        ]) { Color = "#72E89C" }
    ];

    readonly Canvas canvas;
    Lyrics lyrics;

    /// <summary>Theme used to create the sample's stage.</summary>
    public string Theme => canvas.Theme;

    /// <summary>Writable image shared with the settings preview control.</summary>
    public WriteableBitmap Bitmap { get; } = new(new PixelSize(960, 540), new Vector(96, 96),
        PixelFormat.Bgra8888, AlphaFormat.Premul);

    /// <summary>Checks whether any enabled effect needs a running preview clock.</summary>
    /// <param name="settings">Active profile and playback preferences.</param>
    /// <returns>True when successive preview frames can differ.</returns>
    public static bool HasMotion(Settings settings) =>
        settings.LyricJump != LyricJumpMode.Off || settings.Lyrics.Zoom > 100 ||
        settings.Lyrics.Transition != LineTransition.Instant ||
        settings.Lyrics.Highlighting != HighlightTransition.Instant;

    /// <summary>Creates the stage and sample performance using the selected theme.</summary>
    /// <param name="settings">Active profile and playback preferences.</param>
    public LyricSample(Settings settings)
    {
        canvas = new Canvas(settings);
        lyrics = CreateLyrics(settings);
    }

    /// <summary>Builds a short duet with readings, translation and shared lines.</summary>
    /// <param name="settings">Active profile and playback preferences.</param>
    /// <returns>Renderer for the sample performance.</returns>
    Lyrics CreateLyrics(Settings settings) => new(canvas, Voices, settings, [new(0, 3, "en", "Tomorrow's sky")]);

    /// <summary>Rebuilds the sample after the user edits a lyric preference.</summary>
    /// <param name="settings">Updated preferences for the current theme.</param>
    public void Refresh(Settings settings)
    {
        lyrics.Dispose();
        lyrics = CreateLyrics(settings);
    }

    /// <summary>Renders a preview frame into the shared bitmap.</summary>
    /// <param name="time">Position in seconds within the sample loop.</param>
    public void Draw(double time)
    {
        using var buffer = Bitmap.Lock();
        var info = new SKImageInfo(buffer.Size.Width, buffer.Size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info, buffer.Address, buffer.RowBytes);
        canvas.Begin(surface.Canvas, info.Width, info.Height);
        surface.Canvas.Clear(new SKColor(48, 69, 91));
        lyrics.Draw(time);
        canvas.End();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lyrics.Dispose();
        canvas.Dispose();
        Bitmap.Dispose();
    }
}
