using System.Diagnostics;

namespace Karaokous.Separation;

/// <summary>
/// Some drivers produce finite but incorrect EP317 masks. Check selected values
/// against the pinned model's CPU output before processing any audio on a GPU.
/// </summary>
internal static class MaskProbe
{
    static ReadOnlySpan<float> Reference =>
    [
        0.000434f, 0.000043f, 0.000005f, 0.000008f, 0.000047f, 0.000263f,
        0.000015f, 0.002865f, 0.000026f, 0.087830f, 0.428565f, 0.889489f,
        0.810934f, 0.614753f, 0.876133f, 0.956291f, 0.924892f
    ];

    /// <summary>Rejects a backend whose test mask differs from the reference by more than ten percent.</summary>
    public static void Validate(IPredictionModel model)
    {
        var timer = Stopwatch.StartNew();
        float error = RelativeError(Run(model, RoFormerSeparator.InputShape));

        if (error > 0.1f)
            throw new InvalidDataException($"Inaccurate BS-RoFormer vocal mask (relative error {error:F5}, limit 0.1)");

        Console.WriteLine($"BS-RoFormer validation in {timer.Elapsed.TotalSeconds:F2} s (relative error {error:F5})");
    }

    /// <summary>Repeat the exact input sequence used to capture the original CPU reference.</summary>
    internal static float[] Run(IPredictionModel model, long[] shape)
    {
        uint seed = 154752;
        var data = new float[shape.Aggregate(1L, (n, dimension) => n * dimension)];

        for (int i = 0; i < data.Length; i++)
        {
            seed = unchecked(seed * 1664525 + 1013904223);
            data[i] = (seed / (float)uint.MaxValue - 0.5f) * 2;
        }

        model.Predict(data);

        return data;
    }

    /// <summary>Measures the error at the sampled mask positions relative to the CPU reference norm.</summary>
    internal static float RelativeError(float[] mask)
    {
        float error = 0;
        float power = 0;

        for (int i = 0; i < Reference.Length; i++)
        {
            float difference = mask[i * 205226] - Reference[i];
            error += difference * difference;
            power += Reference[i] * Reference[i];
        }

        return MathF.Sqrt(error / power);
    }
}
