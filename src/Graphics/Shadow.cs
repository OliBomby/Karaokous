namespace Karaoke;

// Sample the union of the two soft rectangles on a small alpha map. Using
// their intersection prevents a dark seam between the two lyric rows.
internal sealed class Shadow(Canvas canvas) : IDisposable
{
    const int Width = 400, Height = 68;
    readonly Texture texture = new(canvas.Renderer, Width, Height);
    readonly byte[] pixels = new byte[Width * Height * 4];
    (double, double, int) last;

    static double Smooth(double v)
    {
        var t = Math.Clamp((v + 1) / 2, 0, 1);
        return t * t * (3 - 2 * t);
    }

    public void Draw(double x, double y, double scale, double current, double next, double alpha, double fade)
    {
        var key = (current, next, (int)(fade * 32));
        double w = Math.Max(current, next) + .06 * Canvas.Width;
        if (last != key)
        {
            last = key;
            for (int j = 0; j < Height; j++)
            {
                var dy = (j + .5) * .156 / Height - .058;
                double a = Smooth((.031 - dy) / .027), b = Smooth((dy - .009) / .027);
                double first = a - Smooth((-.031 - dy) / .027);
                double second = b - Smooth((dy - .071) / .027);
                for (int i = 0; i < Width; i++)
                {
                    double dx = Math.Abs((2 * i + 1d) / Width - 1) * w;
                    double u = Smooth((current - dx + 24.59) / 57.37);
                    double v = Smooth((next - dx + 24.59) / 57.37);
                    double coverage = u * first + fade * (v * second - Math.Min(u, v) * Math.Max(0, a + b - 1));
                    pixels[(j * Width + i) * 4 + 3] = (byte)(255 * (1 - Math.Sqrt(1 - .86 * Math.Clamp(coverage, 0, 1))));
                }
            }
            texture.Update(pixels);
        }
        canvas.Draw(texture, x - w * scale, y - .058 * Canvas.Width * scale, 2 * w * scale, .156 * Canvas.Width * scale, alpha);
    }

    public void Dispose() => texture.Dispose();
}
