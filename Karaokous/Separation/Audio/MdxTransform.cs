using System.Numerics;
using System.Runtime.CompilerServices;
using FftFlat;

namespace Karaokous.Separation;

/// <summary>
/// MDX uses 6144 samples. Split the frame into three interleaved 2048-point
/// transforms so FftFlat can use its power-of-two implementation.
/// </summary>
internal sealed class MdxTransform
{
    const int Part = 2048;
    public const int Size = 3 * Part;

    readonly FastFourierTransform fft = new(Part);
    readonly Complex[] scratch = new Complex[Size];
    static readonly Complex[] Phase = new Complex[Size];

    /// <summary>In-place FFT buffer. The forward pass writes only the first half.</summary>
    public Complex[] Frame { get; } = new Complex[Size];

    /// <summary>Precomputes the phase factors that combine the three smaller transforms.</summary>
    static MdxTransform()
    {
        for (int i = 0; i < Size; i++)
            Phase[i] = Complex.FromPolarCoordinates(1, -Math.Tau * i / Size);
    }

    /// <summary>
    /// The inverse needs only the real part. Conjugate the input and reuse the forward
    /// transform. The caller applies the inverse scale together with the window gain.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Transform(bool inverse)
    {
        for (int group = 0; group < 3; group++)
        {
            var samples = scratch.AsSpan(group * Part, Part);

            for (int i = 0; i < Part; i++)
            {
                var value = Frame[3 * i + group];
                samples[i] = inverse ? Complex.Conjugate(value) : value;
            }

            fft.Forward(samples);
        }

        // The model only consumes the positive half of the forward transform.
        int count = inverse ? Size : Size / 2;

        for (int k = 0; k < count; k++)
        {
            int bin = k % Part;
            Frame[k] = scratch[bin]
                + scratch[Part + bin] * Phase[k]
                + scratch[2 * Part + bin] * Phase[2 * k % Size];
        }
    }
}
