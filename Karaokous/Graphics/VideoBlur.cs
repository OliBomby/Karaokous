namespace Karaokous;

/// <summary>Generates the shaded 32 by 18 backing texture for unused space around a video.</summary>
internal sealed class VideoBlur : IDisposable
{
    const int Width = 32;
    const int Height = 18;
    const int Stride = Width * 4;

    static readonly byte[] Shading = Enumerable.Range(0, 256).Select(Dim).ToArray();
    readonly byte[] pixels = new byte[Stride * Height];

    /// <summary>Reusable backdrop owned by this filter and valid until disposal.</summary>
    public StageImage Image { get; } = new(Width, Height, opaque: true);

    /// <summary>Replaces the reusable backdrop from one decoded BGRA video frame.</summary>
    public void Update(ReadOnlySpan<byte> frame, int width, int height)
    {
        Thumbnail(frame, width, height, pixels);
        Image.Update(pixels);
    }

    /// <summary>
    /// Samples the video and applies horizontal and vertical filtering before quantizing the
    /// result.
    /// </summary>
    /// <param name="frame">Packed BGRA pixels in row order.</param>
    /// <param name="width">Source width in pixels.</param>
    /// <param name="height">Source height in pixels.</param>
    /// <param name="output">Destination for the 32 by 18 BGRA thumbnail.</param>
    internal static void Thumbnail(ReadOnlySpan<byte> frame, int width, int height, Span<byte> output)
    {
        Span<ushort> sums = stackalloc ushort[Stride * Height];

        sums.Clear();

        // Keep the 16-sample sums until after both filter passes to
        // avoid rounding away small differences in dark scenes.
        Sample(frame, width, height, sums);
        BlurRows(sums);
        BlurColumnsAndShade(sums, output);
    }

    /// <summary>Accumulates samples from the source image on the fixed blur grid.</summary>
    static void Sample(ReadOnlySpan<byte> frame, int width, int height, Span<ushort> sums)
    {
        for (int y = 0; y < Height * 4; y++)
        {
            int sy = (2 * y + 1) * height / (Height * 8);

            for (int x = 0; x < Width * 4; x++)
            {
                int sx = (2 * x + 1) * width / (Width * 8);
                int source = (sy * width + sx) * 4;
                int dest = (y / 4) * Stride + (x / 4) * 4;

                for (int channel = 0; channel < 3; channel++)
                    sums[dest + channel] += frame[source + channel];
            }
        }
    }

    /// <summary>Applies the horizontal filter while retaining the sample sums.</summary>
    static void BlurRows(Span<ushort> sums)
    {
        Span<ushort> row = stackalloc ushort[Stride];

        for (int y = 0; y < Height; y++)
        {
            var line = sums.Slice(y * Stride, Stride);
            line.CopyTo(row);

            for (int x = 0; x < Width; x++)
                for (int c = 0; c < 3; c++)
                    line[x * 4 + c] = Smooth(row[c..], x, Width, 4);
        }
    }

    /// <summary>Finishes the vertical filter and applies the dimming curve to the output pixels.</summary>
    static void BlurColumnsAndShade(ReadOnlySpan<ushort> sums, Span<byte> output)
    {
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Stride; x += 4)
            {
                int dest = y * Stride + x;

                for (int c = 0; c < 3; c++)
                {
                    int value = Smooth(sums[(x + c)..], y, Height, Stride);
                    output[dest + c] = Shading[(value + 8) / 16];
                }

                output[dest + 3] = 255;
            }
    }

    /// <summary>Weights neighboring samples for one filter pass.</summary>
    static ushort Smooth(ReadOnlySpan<ushort> line, int i, int length, int step) =>
        (ushort)((line[Math.Max(i - 2, 0) * step]
            + 4 * line[Math.Max(i - 1, 0) * step]
            + 6 * line[i * step]
            + 4 * line[Math.Min(i + 1, length - 1) * step]
            + line[Math.Min(i + 2, length - 1) * step] + 8) / 16);

    /// <summary>Maps a color channel to its shaded backdrop intensity.</summary>
    static byte Dim(int value)
    {
        double srgb = value / 255d;
        double linear = srgb <= .04045 ? srgb / 12.92 : Math.Pow((srgb + .055) / 1.055, 2.4);
        linear *= .25;

        double shaded = linear <= .0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - .055;

        return (byte)Math.Round(shaded * 255);
    }

    public void Dispose() => Image.Dispose();
}
