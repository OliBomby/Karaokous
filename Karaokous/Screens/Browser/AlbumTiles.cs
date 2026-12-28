using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Karaokous;

/// <summary>Scrolls repeated cover art smoothly, including across tile boundaries.</summary>
internal sealed class AlbumTiles : Control
{
    public const int Columns = 5;
    const double SecondsPerTile = 20;

    public static readonly StyledProperty<SKImage?> SourceProperty =
        AvaloniaProperty.Register<AlbumTiles, SKImage?>(nameof(Source));

    public static readonly StyledProperty<double> ElapsedProperty =
        AvaloniaProperty.Register<AlbumTiles, double>(nameof(Elapsed));

    /// <summary>Tile borrowed from the browser's song artwork cache.</summary>
    public SKImage? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    /// <summary>Seconds since entering the browser, independent of the current selection.</summary>
    public double Elapsed { get => GetValue(ElapsedProperty); set => SetValue(ElapsedProperty, value); }

    /// <summary>Requests a redraw when the artwork or scroll position changes.</summary>
    static AlbumTiles() => AffectsRender<AlbumTiles>(SourceProperty, ElapsedProperty);

    /// <summary>Positions the repeating shader at the fractional offset for the current frame.</summary>
    public override void Render(DrawingContext context)
    {
        if (Source is not { } image || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        // Five tiles across, with the middle row centered vertically. Moving
        // left by one whole tile every 20 seconds makes the wrap invisible.
        double width = Bounds.Width / Columns;
        double scale = width / image.Width;
        double x = -width * (Elapsed % SecondsPerTile / SecondsPerTile);
        double y = (Bounds.Height - image.Height * scale) / 2;

        // Avalonia's tiled ImageBrush samples the repeated texture at whole
        // pixels. Filter the original tile at the fractional position instead.
        var matrix = SKMatrix.CreateScaleTranslation((float)scale, (float)scale, (float)x, (float)y);
        var shader = image.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat,
            new SKSamplingOptions(SKFilterMode.Linear), matrix);

        context.Custom(new TileFrame(new Rect(Bounds.Size), shader));
    }

    /// <summary>The shader retains the image until the compositor retires this frame.</summary>
    sealed record TileFrame(Rect Bounds, SKShader Shader) : ICustomDrawOperation
    {
        /// <summary>Paints the retained shader across the control using the compositor's canvas.</summary>
        public void Render(ImmediateDrawingContext context)
        {
            using var lease = context.TryGetFeature<ISkiaSharpApiLeaseFeature>()?.Lease()
                ?? throw new InvalidOperationException("Album tiles require a Skia drawing context.");
            using var paint = new SKPaint { Shader = Shader };

            lease.SkCanvas.DrawRect(0, 0, (float)Bounds.Width, (float)Bounds.Height, paint);
        }

        /// <summary>Lets pointer input pass through the background to the browser.</summary>
        public bool HitTest(Point point) => false;

        /// <summary>Each frame owns its shader and must be retired independently.</summary>
        public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

        public void Dispose() => Shader.Dispose();
    }
}
