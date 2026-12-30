using SkiaSharp;

namespace Karaokous;

/// <summary>Builds the soft contrast mask behind lyrics and the guest notice.</summary>
internal sealed class Shadow(Canvas canvas, LyricPreferences preferences) : IDisposable
{
    const int Width = 400;
    const int Height = 68;
    public const double SideInset = .06 * Canvas.Width;
    public const double MaskHeight = Span * Canvas.Width;

    // Vertical coordinates are fractions of the reference canvas width,
    // measured down from the current row. The next row sits at .04.
    const double TopInset = .058;
    const double Span = .156;
    const double SoftEdge = .027;
    const double HalfBand = .031;
    const double NextRow = LyricLayout.RowSpacingFraction;

    readonly StageImage texture = new(Width, Height);
    readonly byte[] pixels = new byte[Width * Height * 4];
    (double Current, double Next, int FadeStep, int Opacity) last;

    /// <summary>Positions the mask and adjusts its strength for the visible lines.</summary>
    public void Draw(double x, double y, double scale, double current, double next, double alpha, double fade, double? span = null)
    {
        double halfWidth = Math.Max(current, next) + SideInset;

        // Quantize only the cache key. The mask uses the actual preview opacity.
        var key = (current, next, (int)(fade * 32), preferences.ShadowOpacity);

        if (last != key)
        {
            last = key;
            FillMask(pixels, halfWidth, current, next, fade, key.ShadowOpacity);
            texture.Update(pixels);
        }

        double left = x - halfWidth * scale;
        double top = y - TopInset * Canvas.Width * scale;

        double height = span.HasValue ? MaskHeight - LyricLayout.RowSpacing + span.Value : MaskHeight;
        canvas.DrawShadow(texture, left, top, 2 * halfWidth * scale, height * scale, alpha);
    }

    /// <summary>Uses two equally wide, fully visible rows for a static block of text.</summary>
    public static SKBitmap CreateMask(double textWidth)
    {
        var bitmap = new SKBitmap(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        bitmap.Erase(SKColors.Transparent);
        double half = textWidth / 2;
        FillMask(bitmap.GetPixelSpan(), half + SideInset, half, half, 1, LyricPreferences.DefaultShadowOpacity);
        return bitmap;
    }

    /// <summary>Rebuilds the mask for the current text widths and transition between rows.</summary>
    static void FillMask(Span<byte> pixels, double halfWidth, double current, double next, double fade, int percent)
    {
        double maxOpacity = percent / 100d;
        for (int row = 0; row < Height; row++)
        {
            double y = (row + .5) * Span / Height - TopInset;
            double currentBottom = Smooth((HalfBand - y) / SoftEdge);
            double nextTop = Smooth((y - (NextRow - HalfBand)) / SoftEdge);
            double currentBand = currentBottom - Smooth((-HalfBand - y) / SoftEdge);
            double nextBand = nextTop - Smooth((y - (NextRow + HalfBand)) / SoftEdge);
            double overlap = Math.Max(0, currentBottom + nextTop - 1);

            for (int column = 0; column < Width; column++)
            {
                double distance = Math.Abs((2 * column + 1d) / Width - 1) * halfWidth;
                double first = HorizontalMask(current, distance);
                double second = HorizontalMask(next, distance);

                // Subtract the intersection once to avoid a dark seam.
                double shared = Math.Min(first, second) * overlap;
                double coverage = first * currentBand + fade * (second * nextBand - shared);
                double opacity = maxOpacity * Math.Clamp(coverage, 0, 1);
                pixels[(row * Width + column) * 4 + 3] = (byte)(255 * (1 - Math.Sqrt(1 - opacity)));
            }
        }
    }

    /// <summary>Computes the horizontal fade beyond the text edge.</summary>
    static double HorizontalMask(double textHalfWidth, double distance)
    {
        const double padding = 24.59;
        const double feather = 57.37;

        return Smooth((textHalfWidth - distance + padding) / feather);
    }

    /// <summary>Eases a mask transition between transparent and fully shaded.</summary>
    static double Smooth(double value)
    {
        double t = Math.Clamp((value + 1) / 2, 0, 1);
        return t * t * (3 - 2 * t);
    }

    public void Dispose() => texture.Dispose();
}
