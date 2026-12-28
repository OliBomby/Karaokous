using System.Runtime.InteropServices;

namespace Karaokous.Separation;

/// <summary>
/// Reads the seekable 44.1 kHz stereo float file produced by FFmpeg. Positions and
/// lengths count stereo frames, even though each buffer holds interleaved samples.
/// </summary>
internal sealed class StereoTrack
{
    const int BytesPerFrame = 2 * sizeof(float);
    readonly Stream source;

    /// <summary>Borrows a seekable stream containing complete stereo frames. The caller retains ownership.</summary>
    public StereoTrack(Stream source)
    {
        if (source.Length == 0 || source.Length % BytesPerFrame != 0)
            throw new InvalidDataException("Expected nonempty stereo float audio.");

        this.source = source;
    }

    /// <summary>Total stereo frames in the recording.</summary>
    public long Length => source.Length / BytesPerFrame;

    /// <summary>Reads as many complete frames as fit, leaving the rest of the buffer untouched.</summary>
    public int Read(long start, Span<float> buffer)
    {
        int count = (int)Math.Min(Length - start, buffer.Length / 2);
        source.Position = start * BytesPerFrame;
        source.ReadExactly(MemoryMarshal.AsBytes(buffer[..(2 * count)]));

        return count;
    }

    /// <summary>Builds a periodic Hann window shared by the forward and inverse transforms.</summary>
    public static float[] Hann(int size)
    {
        var window = new float[size];

        for (int i = 0; i < size; i++)
        {
            float sine = MathF.Sin(MathF.PI * i / size);
            window[i] = sine * sine;
        }

        return window;
    }
}
