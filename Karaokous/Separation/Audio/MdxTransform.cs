using System.Numerics;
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
    readonly Complex[] phase = new Complex[Size];

    public Complex[] Frame { get; } = new Complex[Size];

    public MdxTransform()
    {
        for (int i = 0; i < Size; i++)
            phase[i] = Complex.FromPolarCoordinates(1, -Math.Tau * i / Size);
    }

    /// <summary>
    /// The inverse needs only the real part. Conjugate the input and reuse the forward
    /// transform. The caller applies the inverse scale together with the window gain.
    /// </summary>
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

        for (int k = 0; k < Size; k++)
        {
            int bin = k % Part;
            Frame[k] = scratch[bin]
                + scratch[Part + bin] * phase[k]
                + scratch[2 * Part + bin] * phase[2 * k % Size];
        }
    }
}
