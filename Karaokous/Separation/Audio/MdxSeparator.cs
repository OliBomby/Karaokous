using System.Numerics;
using static Karaokous.Separation.MdxTransform;

namespace Karaokous.Separation;

/// <summary>
/// MDX-Net predicts the instrumental spectrum directly. Each prediction includes
/// context at either end and overlaps the next prediction by 8192 stereo frames.
/// </summary>
internal sealed class MdxSeparator
{
    const int Bins = Size / 2;
    const int Hop = 1024;
    const int Frames = 256;
    const int Plane = Bins * Frames;
    const int Window = (Frames - 1) * Hop + Size;
    const int Margin = 16 * Hop;
    internal const int Blend = 8 * Hop;
    internal const int Step = Window - 2 * Margin - Blend;

    internal static readonly long[] Shape = [1, 4, Bins, Frames];

    readonly MdxTransform fft = new();
    readonly float[] hann = StereoTrack.Hann(Size);
    readonly float[] spectrum = new float[4 * Plane];
    readonly float[] audio = new float[2 * Window];
    readonly float[] tail = new float[2 * Blend];

    /// <summary>Delivers the center of each window, without the input padding or trailing context.</summary>
    public void Separate(StereoTrack source, Action<float[]> predict, Action<ReadOnlySpan<float>> write)
    {
        for (long start = 0; start < source.Length; start += Step)
        {
            Array.Clear(audio);
            source.Read(Math.Max(start - Margin, 0), audio.AsSpan(start == 0 ? 2 * Margin : 0));

            Analyze();
            predict(spectrum);
            Synthesize();

            var body = audio.AsSpan(2 * Margin);

            if (start > 0)
            {
                for (int i = 0; i < tail.Length; i++)
                {
                    float fade = (i / 2) / (float)Blend;
                    body[i] = tail[i] * (1 - fade) + body[i] * fade;
                }
            }

            int count = (int)Math.Min(Step, source.Length - start);
            body.Slice(2 * Step, tail.Length).CopyTo(tail);

            // UVR's compensation gain applies once, after blending the overlap.
            for (int i = 0; i < 2 * count; i++)
                body[i] *= 1.022f;

            write(body[..(2 * count)]);
        }
    }

    // Planes are left real, left imaginary, right real and right imaginary.
    // UVR omits Nyquist and suppresses the three lowest bins.
    void Analyze()
    {
        for (int plane = 0; plane < 4; plane++)
            spectrum.AsSpan(plane * Plane, 3 * Frames).Clear();

        for (int channel = 0; channel < 2; channel++)
        {
            for (int t = 0; t < Frames; t++)
            {
                for (int i = 0; i < Size; i++)
                    fft.Frame[i] = audio[2 * (t * Hop + i) + channel] * hann[i];

                fft.Transform(inverse: false);

                for (int bin = 3; bin < Bins; bin++)
                {
                    int k = (2 * channel * Bins + bin) * Frames + t;
                    spectrum[k] = (float)fft.Frame[bin].Real;
                    spectrum[k + Plane] = (float)fft.Frame[bin].Imaginary;
                }
            }
        }
    }

    void Synthesize()
    {
        // Six overlapping periodic Hann windows have squared gain 6 * 3/8.
        const float scale = 1 / (Size * 2.25f);
        Array.Clear(audio);

        for (int channel = 0; channel < 2; channel++)
        {
            for (int t = 0; t < Frames; t++)
            {
                fft.Frame[Bins] = Complex.Zero;

                for (int bin = 0; bin < Bins; bin++)
                {
                    int k = (2 * channel * Bins + bin) * Frames + t;
                    var value = new Complex(spectrum[k], spectrum[k + Plane]);
                    fft.Frame[bin] = value;

                    if (bin != 0)
                        fft.Frame[Size - bin] = Complex.Conjugate(value);
                }

                fft.Transform(inverse: true);

                for (int i = 0; i < Size; i++)
                    audio[2 * (t * Hop + i) + channel] += (float)fft.Frame[i].Real * hann[i] * scale;
            }
        }
    }
}
