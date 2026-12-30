using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace Karaokous;

/// <summary>Draw a sample through the stage renderer so every setting uses its real metrics.</summary>
internal sealed class LyricSample : IDisposable
{
    static readonly Phrase Example = new([
        new Syllable(0, 1, "明日")
        {
            Reading = [new(0, .3, "あ"), new(.3, .7, "し"), new(.7, 1, "た")],
            Hints = new(Transition: HighlightTransition.Wipe),
            Golden = true
        },
        new(1, 2, " の"), new(2, 3, " 空")
    ])
    {
        Position = new(0, 3, .1, .14, 7),
        Alternatives = [
            new("en", false, [new(0, 3, "Tomorrow’s sky")]),
            new("ja-Latn", true, [new(0, 1, "Ashita"), new(1, 2, " no"), new(2, 3, " sora")])
        ]
    };

    static readonly LyricHints SampleFont = new("FreeSans", Weight: 400, Outline: new(1.5, "#10264A"),
        TextColor: "#72E89C", HighlightColor: "#FFFFFF");
    static readonly Phrase Chorus = new([new(4.1, 5, "Together")])
    {
        Shared = true,
        Position = new(3.6, 5, .5, .5, 5)
    };
    static readonly Part[] Voices = [
        new("P1", [Example, new([new(3, 4, "Your turn", Freestyle: true)]) { Position = new(2.6, 4, .1, .3, 7) }, Chorus])
            { Color = "#FFAA66" },
        new("P2", [new([
            new Syllable(0, 1, "One") { Rap = true, Hints = SampleFont with { Transition = HighlightTransition.Instant } },
            new(1, 2, " two") { Hints = SampleFont }, new(2, 3, " three") { Hints = SampleFont }
        ]) { Position = new(0, 3, .9, .86, 3) }, Chorus])
            { Color = "#72E89C" }
    ];

    readonly Canvas canvas;
    readonly Lyrics lyrics;

    public WriteableBitmap Bitmap { get; } = new(new PixelSize(960, 540), new Vector(96, 96),
        PixelFormat.Bgra8888, AlphaFormat.Premul);

    public static bool HasMotion(Settings settings) =>
        settings.LyricJump != LyricJumpMode.Off || settings.Lyrics.Zoom > 100 ||
        settings.Lyrics.Transition != LineTransition.Instant ||
        settings.Lyrics.Highlighting != HighlightTransition.Instant || settings.Lyrics.ChartHighlight ||
        settings.Lyrics.Golden != GoldenEffect.Off;

    public LyricSample(Settings settings)
    {
        canvas = new Canvas(settings);
        lyrics = new Lyrics(canvas, Voices, settings);
    }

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

    public void Dispose()
    {
        lyrics.Dispose();
        canvas.Dispose();
        Bitmap.Dispose();
    }
}
