using System.Numerics;
using System.Runtime.CompilerServices;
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

    readonly FrameTransforms<MdxTransform> transforms = new(Frames, Size, Hop, Window, 0, () => new());
    readonly float[] hann = StereoTrack.Hann(Size);
    readonly float[] audio = new float[2 * Window];
    readonly float[] tail = new float[2 * Blend];
    float[] spectrum = new float[4 * Plane];

    /// <summary>Delivers the center of each window, without the input padding or trailing context.</summary>
    /// <param name="source">Seekable stereo recording at 44.1 kHz.</param>
    /// <param name="predict">Replaces the spectrum in place while other windows may be processed.</param>
    /// <param name="write">Consumes interleaved stereo samples before the buffer is reused.</param>
    public void Separate(StereoTrack source, Action<float[]> predict, Action<ReadOnlySpan<float>> write)
    {
        Prepare(source, 0);

        if (source.Length <= Step)
        {
            predict(spectrum);
            Emit(0, source.Length, write);
            return;
        }

        // Two spectra suffice. While the model owns one, the audio thread drains the
        // previous prediction and reuses its buffer to prepare the next window.
        var spare = new float[spectrum.Length];
        long start = 0;

        for (; start < source.Length; start += Step)
        {
            var current = spectrum;
            spectrum = spare;
            var prediction = Task.Run(() => predict(current));

            try
            {
                if (start > 0)
                    Emit(start - Step, source.Length, write);

                if (start + Step < source.Length)
                    Prepare(source, start + Step);
            }
            finally
            {
                // Even on an I/O failure, join the prediction before disposing the model.
                prediction.GetAwaiter().GetResult();
            }

            spare = current;
        }

        spectrum = spare;
        Emit(start - Step, source.Length, write);
    }

    /// <summary>
    /// Reads a window with silent padding and clears the three low bins skipped by the forward
    /// transform.
    /// </summary>
    void Prepare(StereoTrack source, long start)
    {
        Array.Clear(audio);
        source.Read(Math.Max(start - Margin, 0), audio.AsSpan(start == 0 ? 2 * Margin : 0));

        for (int plane = 0; plane < 4; plane++)
            spectrum.AsSpan(plane * Plane, 3 * Frames).Clear();

        transforms.Analyze(Analyze);
    }

    /// <summary>
    /// Reconstructs the predicted window, blends it with the saved tail and writes only the remaining
    /// song frames that belong to this step.
    /// </summary>
    void Emit(long start, long length, Action<ReadOnlySpan<float>> write)
    {
        Array.Clear(audio);
        transforms.Synthesize(Synthesize);

        var body = audio.AsSpan(2 * Margin);

        if (start > 0)
        {
            for (int i = 0; i < tail.Length; i++)
            {
                float fade = (i / 2) / (float)Blend;
                body[i] = tail[i] * (1 - fade) + body[i] * fade;
            }
        }

        int count = (int)Math.Min(Step, length - start);
        body.Slice(2 * Step, tail.Length).CopyTo(tail);

        // UVR's compensation gain applies once, after blending the overlap.
        for (int i = 0; i < 2 * count; i++)
            body[i] *= 1.022f;

        write(body[..(2 * count)]);
    }

    /// <summary>
    /// Writes the real and imaginary planes for each channel, left first. MDX omits Nyquist and
    /// suppresses the three lowest bins.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void Analyze(MdxTransform fft, int first, int end)
    {
        for (int channel = 0; channel < 2; channel++)
        {
            for (int t = first; t < end; t++)
            {
                for (int i = 0; i < Size; i++)
                    fft.Frame[i] = audio[2 * (t * Hop + i) + channel] * hann[i];

                fft.Transform(inverse: false);

                for (int bin = 3; bin < Bins; bin++)
                {
                    int spectrumOffset = (2 * channel * Bins + bin) * Frames + t;

                    spectrum[spectrumOffset] = (float)fft.Frame[bin].Real;
                    spectrum[spectrumOffset + Plane] = (float)fft.Frame[bin].Imaginary;
                }
            }
        }
    }

    /// <summary>
    /// Restores the conjugate frequencies and sums the windowed inverse transforms over this worker's
    /// output samples.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void Synthesize(MdxTransform fft, int first, int end, int startSample, int endSample)
    {
        // Six overlapping periodic Hann windows have squared gain 6 * 3/8.
        const float scale = 1 / (Size * 2.25f);

        for (int channel = 0; channel < 2; channel++)
        {
            for (int t = first; t < end; t++)
            {
                fft.Frame[Bins] = Complex.Zero;

                for (int bin = 0; bin < Bins; bin++)
                {
                    int spectrumOffset = (2 * channel * Bins + bin) * Frames + t;
                    var value = new Complex(spectrum[spectrumOffset], spectrum[spectrumOffset + Plane]);

                    fft.Frame[bin] = value;

                    if (bin != 0)
                        fft.Frame[Size - bin] = Complex.Conjugate(value);
                }

                fft.Transform(inverse: true);

                int start = t * Hop;

                for (int i = Math.Max(0, startSample - start); i < Math.Min(Size, endSample - start); i++)
                    audio[2 * (start + i) + channel] += (float)fft.Frame[i].Real * hann[i] * scale;
            }
        }
    }
}
