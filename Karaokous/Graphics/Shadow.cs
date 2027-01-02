using SkiaSharp;

namespace Karaokous;

/// <summary>Builds the soft contrast mask behind lyrics and notices.</summary>
/// <param name="canvas">Stage canvas used to draw the performance.</param>
/// <param name="preferences">Lyric shadow strength.</param>
internal sealed class Shadow(Canvas canvas, LyricPreferences preferences) : IDisposable
{
    const int Width = 400;
    const int Height = 68;
    public const double SideInset = .06 * Canvas.Width;
    public const double MaskHeight = Span * Canvas.Width;

    /// <summary>Height of the centered notification mask in stage units.</summary>
    public const double SingleLineHeight = 2 * TopInset * Canvas.Width;

    // Vertical coordinates are fractions of the reference canvas width,
    // measured down from the current row. Default row spacing is .04.
    const double TopInset = .058;
    const double Span = .156;
    const double SoftEdge = .027;
    const double HalfBand = .031;

    /// <summary>Text extent relative to the current lyric baseline, including readings above or a translation below.</summary>
    /// <param name="HalfWidth">Unscaled distance to either horizontal edge.</param>
    /// <param name="Top">Upper extent relative to the anchor.</param>
    /// <param name="Bottom">Lower extent relative to the anchor.</param>
    /// <param name="Fade">Band opacity relative to the whole mask.</param>
    internal readonly record struct Band(double HalfWidth, double Top, double Bottom, double Fade = 1)
    {
        /// <summary>Band with opacity quantized to avoid rebuilding the mask on every fade step.</summary>
        public Band CacheKey => this with { Fade = (int)(Fade * 32) / 32d };
    }

    readonly StageImage texture = new(Width, Height);
    readonly byte[] pixels = new byte[Width * Height * 4];
    (Band Current, Band Next, Band Later, int Opacity) last;

    /// <summary>Positions the mask and adjusts its strength for the visible lines.</summary>
    /// <param name="x">Horizontal anchor in stage units.</param>
    /// <param name="y">Vertical anchor in stage units.</param>
    /// <param name="scale">Panel scale.</param>
    /// <param name="alpha">Visibility from zero to one.</param>
    /// <param name="current">Band anchored at the first visible line.</param>
    /// <param name="next">Optional band for the next preview.</param>
    /// <param name="later">Optional band for the second preview.</param>
    public void Draw(double x, double y, double scale, double alpha, Band current, Band next = default, Band later = default)
    {
        double halfWidth = Math.Max(current.HalfWidth, Math.Max(next.HalfWidth, later.HalfWidth)) + SideInset;
        double bottom = Math.Max(current.Bottom, Math.Max(next.Bottom, later.Bottom));
        double span = Span + (Math.Max(0, bottom - LyricLayout.RowSpacing) - current.Top) / Canvas.Width;

        var key = (current, next.CacheKey, later.CacheKey, preferences.ShadowOpacity);

        if (last != key)
        {
            last = key;
            FillMask(pixels, halfWidth, span, current, next, later, key.ShadowOpacity);
            texture.Update(pixels);
        }

        double left = x - halfWidth * scale;
        double top = y + (current.Top - TopInset * Canvas.Width) * scale;

        canvas.DrawShadow(texture, left, top, 2 * halfWidth * scale, span * Canvas.Width * scale, alpha);
    }

    /// <summary>Centers a static mask on a single notification or a taller guest notice.</summary>
    /// <param name="textWidth">Width of the notice in stage units.</param>
    /// <param name="singleLine">True for a short notice, false for a two-line guest prompt.</param>
    /// <returns>Bitmap owned by the caller.</returns>
    public static SKBitmap CreateMask(double textWidth, bool singleLine)
    {
        var bitmap = new SKBitmap(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        bitmap.Erase(SKColors.Transparent);
        double half = textWidth / 2;
        Band next = singleLine ? default : new(half, LyricLayout.RowSpacing, LyricLayout.RowSpacing);
        FillMask(bitmap.GetPixelSpan(), half + SideInset, singleLine ? 2 * TopInset : Span,
            new(half, 0, 0), next, default, LyricPreferences.DefaultShadowOpacity);
        return bitmap;
    }

    /// <summary>Rebuilds the mask for the current text widths and transition between rows.</summary>
    /// <param name="pixels">Destination BGRA pixel buffer.</param>
    /// <param name="halfWidth">Horizontal mask extent from its center.</param>
    /// <param name="span">Mask height as a fraction of canvas width.</param>
    /// <param name="current">Band anchored at the first visible line.</param>
    /// <param name="next">Optional band for the next preview.</param>
    /// <param name="later">Optional band for the second preview.</param>
    /// <param name="percent">Peak opacity from zero to 100.</param>
    static void FillMask(Span<byte> pixels, double halfWidth, double span, Band current, Band next, Band later, int percent)
    {
        double maxOpacity = percent / 100d;
        for (int row = 0; row < Height; row++)
        {
            // Increase the canvas area for readings, keeping the soft edges at their original size.
            double y = (row + .5) * span / Height - TopInset + current.Top / Canvas.Width;
            double currentBottom = BottomCoverage(current, y);
            double nextTop = TopCoverage(next, y), nextBottom = BottomCoverage(next, y);
            double laterTop = TopCoverage(later, y);
            double currentBand = currentBottom + TopCoverage(current, y) - 1;
            double nextBand = nextBottom + nextTop - 1;
            double laterBand = BottomCoverage(later, y) + laterTop - 1;
            double overlap = Math.Max(0, currentBottom + nextTop - 1);
            double laterOverlap = Math.Max(0, nextBottom + laterTop - 1);

            for (int column = 0; column < Width; column++)
            {
                double distance = Math.Abs((2 * column + 1d) / Width - 1) * halfWidth;
                double first = HorizontalMask(current.HalfWidth, distance);
                double second = HorizontalMask(next.HalfWidth, distance);

                // Subtract the intersection once to avoid a dark seam.
                double shared = Math.Min(first, second) * overlap;
                double coverage = first * currentBand + next.Fade * (second * nextBand - shared);
                if (later.Fade > 0)
                {
                    double third = HorizontalMask(later.HalfWidth, distance);
                    coverage += later.Fade * (third * laterBand - Math.Min(second, third) * laterOverlap);
                }
                double opacity = maxOpacity * Math.Clamp(coverage, 0, 1);
                pixels[(row * Width + column) * 4 + 3] = (byte)(255 * (1 - Math.Sqrt(1 - opacity)));
            }
        }
    }

    /// <summary>Softens the upper edge of a shadow band.</summary>
    /// <param name="line">Band being sampled.</param>
    /// <param name="y">Vertical position as a fraction of canvas width.</param>
    /// <returns>Coverage factor at the sampled height.</returns>
    static double TopCoverage(Band line, double y) => Smooth((y - (line.Top / Canvas.Width - HalfBand)) / SoftEdge);

    /// <summary>Softens the lower edge of a shadow band.</summary>
    /// <param name="line">Band being sampled.</param>
    /// <param name="y">Vertical position as a fraction of canvas width.</param>
    /// <returns>Coverage factor at the sampled height.</returns>
    static double BottomCoverage(Band line, double y) => Smooth((line.Bottom / Canvas.Width + HalfBand - y) / SoftEdge);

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
