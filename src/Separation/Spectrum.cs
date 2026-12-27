using MathNet.Numerics;
using MathNet.Numerics.IntegralTransforms;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Karaoke;

// Both models operate on complex stereo spectra. MDX predicts the backing
// directly. RoFormer predicts a complex vocal mask in a different axis order.
internal sealed class Spectrum(bool roformer)
{
    readonly int fft = roformer ? 2048 : 6144;
    readonly int bins = roformer ? 1025 : 3072;
    readonly int frames = roformer ? 801 : 256;
    readonly int hop = roformer ? 441 : 1024;
    public int Samples => roformer ? 352800 : 267264;
    public int Margin => roformer ? 0 : 16384;
    public int Overlap => roformer ? Samples / 2 : 8192;

    public static int Reflect(int index, int length)
    {
        if (length <= 1) return 0;
        int period = 2 * (length - 1);
        int p = Math.Abs(index % period);
        return Math.Min(p, period - p);
    }

    int Index(int frame, int bin, int channel) => roformer
        ? (frame * bins + bin) * 4 + 2 * channel
        : ((2 * channel * bins + bin) * frames + frame);

    public float[] Predict(float[] audio, InferenceSession model, CancellationToken token)
    {
        var hann = Enumerable.Range(0, fft).Select(i => (float)Math.Pow(Math.Sin(Math.PI * i / fft), 2)).ToArray();
        int half = roformer ? fft / 2 : 0;
        var spectrum = new float[4 * frames * bins];
        int stride = roformer ? 1 : frames * bins;
        var work = new Complex32[fft];

        for (int t = 0; t < frames; t++)
            for (int channel = 0; channel < 2; channel++)
            {
                token.ThrowIfCancellationRequested();
                for (int i = 0; i < fft; i++)
                {
                    int sample = Reflect(t * hop + i - half, Samples);
                    work[i] = new(audio[2 * sample + channel] * hann[i], 0);
                }
                Fourier.Forward(work, FourierOptions.Matlab);
                // MDX training excludes Nyquist and the lowest three bins.
                for (int b = roformer ? 0 : 3; b < bins; b++)
                {
                    int k = Index(t, b, channel);
                    spectrum[k] = work[b].Real;
                    spectrum[k + stride] = work[b].Imaginary;
                }
            }

        int[] shape = roformer ? [1, frames, 4 * bins] : [1, 4, bins, frames];
        var input = new DenseTensor<float>(spectrum, shape);
        using var output = model.Run([NamedOnnxValue.CreateFromTensor(model.InputNames[0], input)]);
        var prediction = output.First().AsTensor<float>().ToArray();
        var result = new float[audio.Length];
        var weights = new float[Samples];

        for (int t = 0; t < frames; t++)
            for (int channel = 0; channel < 2; channel++)
            {
                token.ThrowIfCancellationRequested();
                work[fft / 2] = default;
                for (int b = 0; b < bins; b++)
                {
                    int k = Index(t, b, channel);
                    int j = roformer ? ((b * 2 + channel) * frames + t) * 2 : k;
                    var value = new Complex32(prediction[j], prediction[j + stride]);
                    if (roformer) value *= new Complex32(spectrum[k], spectrum[k + 1]);
                    work[b] = value;
                    if (b > 0 && b < fft / 2) work[fft - b] = value.Conjugate();
                }
                Fourier.Inverse(work, FourierOptions.Matlab);
                for (int i = 0; i < fft; i++)
                {
                    int pos = t * hop + i - half;
                    if (pos < 0 || pos >= Samples) continue;
                    result[2 * pos + channel] += work[i].Real * hann[i];
                    if (channel == 0) weights[pos] += hann[i] * hann[i];
                }
            }

        for (int i = 0; i < result.Length; i++)
        {
            float sample = result[i] / Math.Max(weights[i / 2], .0001f);
            result[i] = roformer ? audio[i] - sample : sample;
            if (!float.IsFinite(result[i])) throw new InvalidDataException("Non-finite model prediction");
        }
        return result;
    }
}
