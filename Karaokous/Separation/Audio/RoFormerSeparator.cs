using System.Numerics;
using System.Runtime.CompilerServices;
using FftFlat;

namespace Karaokous.Separation;

/// <summary>
/// BS-RoFormer predicts a complex vocal mask. Subtract the reconstructed vocals
/// from the original stereo samples to keep the instrumental on the same timeline.
/// </summary>
internal sealed class RoFormerSeparator
{
    const int Size = 2048;
    const int Hop = 441;
    const int Bins = Size / 2 + 1;
    internal const int Window = 8 * 44100;
    internal const int Frames = Window / Hop + 1;
    const int Step = Window / 2;
    const int Fade = Window / 10;

    internal static readonly long[] InputShape = [1, Frames, Bins * 4];
    internal static readonly long[] OutputShape = [1, 1, Bins * 2, Frames, 2];

    /// <summary>Keeps FFT state and complex samples private to one worker.</summary>
    sealed class Transform
    {
        public readonly FastFourierTransform Fft = new(Size);
        public readonly Complex[] Frame = new Complex[Size];
    }

    readonly FrameTransforms<Transform> transforms = new(Frames, Size, Hop, Window, Size / 2, () => new());
    readonly float[] hann = StereoTrack.Hann(Size);
    readonly float[] spectrum = new float[Frames * Bins * 4];
    readonly float[] mask = new float[Frames * Bins * 4];
    readonly float[] audio = new float[Window * 2];
    readonly float[] scale;

    /// <summary>Precomputes the gain needed to undo overlapping analysis and synthesis windows.</summary>
    public RoFormerSeparator()
    {
        // The hop does not divide the FFT size. Normalize by the actual window
        // energy at each sample. FftFlat already normalizes the inverse FFT.
        var energy = new float[Window + Size];

        for (int t = 0; t < Frames; t++)
            for (int i = 0; i < Size; i++)
                energy[t * Hop + i] += hann[i] * hann[i];

        scale = new float[Window];

        for (int i = 0; i < Window; i++)
            scale[i] = 1 / energy[Size / 2 + i];
    }

    /// <summary>Advances by four seconds, using mirrored context at both ends of a song.</summary>
    /// <param name="source">Seekable stereo recording at 44.1 kHz.</param>
    /// <param name="predict">Replaces a copy of the input spectrum with a frequency-major vocal mask.</param>
    /// <param name="write">Consumes interleaved stereo samples before the buffer is reused.</param>
    public void Separate(StereoTrack source, Action<float[]> predict, Action<ReadOnlySpan<float>> write)
    {
        var input = new float[2 * (Step + Window)];
        var tail = new float[2 * Step];

        // Only a full-length song needs the extra prediction before time zero.
        bool shortClip = source.Length < Window;
        long start = shortClip ? 0 : -Step;

        for (; start < source.Length; start += Step)
        {
            // Keep one step of original audio for reflection across the last sample.
            long origin = Math.Max(0, start - Step);
            int available = source.Read(origin, input);
            FillWindow(input, (int)(start - origin), available);

            transforms.Analyze(Analyze);
            spectrum.CopyTo(mask, 0);
            predict(mask);
            transforms.Synthesize(SubtractVocals);

            if (shortClip)
            {
                write(audio.AsSpan(0, 2 * available));
                return;
            }

            if (start >= 0)
            {
                int count = (int)Math.Min(Step, source.Length - start);
                Crossfade(tail, count);
                write(audio.AsSpan(0, 2 * count));
            }

            audio.AsSpan(2 * Step).CopyTo(tail);
        }
    }

    /// <summary>Copies a stereo window, reflecting samples that fall outside the recording.</summary>
    /// <param name="input">Interleaved left and right samples.</param>
    /// <param name="start">First stereo frame relative to the input buffer. May be negative.</param>
    /// <param name="available">Number of complete stereo frames in the buffer.</param>
    void FillWindow(float[] input, int start, int available)
    {
        for (int i = 0; i < Window; i++)
        {
            int at = Reflect(start + i, available);
            audio[2 * i] = input[2 * at];
            audio[2 * i + 1] = input[2 * at + 1];
        }
    }

    /// <summary>Mirrors an index without repeating either edge, even for clips only a few samples long.</summary>
    static int Reflect(int index, int length)
    {
        if ((uint)index < length)
            return index;

        if (length <= 1)
            return 0;

        int period = 2 * (length - 1);
        int position = Math.Abs(index) % period;

        return Math.Min(position, period - position);
    }

    /// <summary>Blends the previous prediction's tail into the start of the current instrumental window.</summary>
    void Crossfade(float[] tail, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float incoming = Math.Min(i, Fade);
            float outgoing = Math.Min(Step - 1 - i, Fade);
            float blend = incoming / (incoming + outgoing);

            for (int k = 2 * i; k < 2 * i + 2; k++)
                audio[k] = tail[k] * (1 - blend) + audio[k] * blend;
        }
    }

    /// <summary>Writes each frame in frequency order with a real and imaginary pair for each channel.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void Analyze(Transform transform, int first, int end)
    {
        var frame = transform.Frame;

        for (int t = first; t < end; t++)
        {
            int start = t * Hop - Size / 2;

            for (int channel = 0; channel < 2; channel++)
            {
                for (int i = 0; i < Size; i++)
                    frame[i] = audio[2 * Reflect(start + i, Window) + channel] * hann[i];

                transform.Fft.Forward(frame);

                for (int bin = 0; bin < Bins; bin++)
                {
                    int spectrumOffset = (t * Bins + bin) * 4 + 2 * channel;

                    spectrum[spectrumOffset] = (float)frame[bin].Real;
                    spectrum[spectrumOffset + 1] = (float)frame[bin].Imaginary;
                }
            }
        }
    }

    /// <summary>
    /// Converts the masked spectrum back to vocals and subtracts each windowed frame from the
    /// original stereo audio.
    /// </summary>
    /// <param name="transform">FFT and scratch buffer owned by this worker.</param>
    /// <param name="first">First FFT frame, including overlap from the preceding batch.</param>
    /// <param name="end">Exclusive end of the FFT frame range.</param>
    /// <param name="startSample">First sample per channel this worker may update.</param>
    /// <param name="endSample">Exclusive end of this worker's sample range.</param>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void SubtractVocals(Transform transform, int first, int end, int startSample, int endSample)
    {
        var frame = transform.Frame;

        for (int t = first; t < end; t++)
        {
            int start = t * Hop - Size / 2;

            for (int channel = 0; channel < 2; channel++)
            {
                // The input is time-major, but the mask is frequency-major.
                for (int bin = 0; bin < Bins; bin++)
                {
                    int spectrumOffset = (t * Bins + bin) * 4 + 2 * channel;
                    int maskOffset = ((bin * 2 + channel) * Frames + t) * 2;

                    var sample = new Complex(spectrum[spectrumOffset], spectrum[spectrumOffset + 1]);
                    var vocal = sample * new Complex(mask[maskOffset], mask[maskOffset + 1]);

                    frame[bin] = vocal;

                    if (bin != 0 && bin != Size / 2)
                        frame[Size - bin] = Complex.Conjugate(vocal);
                }

                transform.Fft.Inverse(frame);

                // Neighboring workers reconstruct the overlap but write disjoint samples.
                for (int i = Math.Max(0, startSample - start); i < Math.Min(Size, endSample - start); i++)
                {
                    int at = start + i;
                    audio[2 * at + channel] -= (float)frame[i].Real * hann[i] * scale[at];
                }
            }
        }
    }
}
