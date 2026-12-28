using System.Runtime.InteropServices;
using Karaokous.Separation;
using static Karaokous.Separation.Ep317;

namespace Karaokous.Tests;

/// <summary>Exercises the worker's audio boundaries and backend choices without downloading models.</summary>
public sealed class SeparationTests
{
    [Fact]
    public void MdxDrainsEachWindowOnceAndKeepsThePredictionOrder()
    {
        const int step = MdxSeparator.Step;
        var samples = new float[2 * (3 * step + 1)];

        for (int i = 0; i < 3; i++)
            samples[2 * (i * step + step / 2)] = .5f;

        using var source = new MemoryStream(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray());
        var peaks = new List<float>();
        int prediction = 0;

        void Predict(float[] spectrum)
        {
            if (++prediction == 2)
                Array.Clear(spectrum);
        }

        new MdxSeparator().Separate(new StereoTrack(source), Predict, block =>
            peaks.Add(block.Length == 2 ? block[0] : block[step]));

        Assert.Equal(4, prediction);
        Assert.Equal(4, peaks.Count);
        Assert.InRange(peaks[0], .50f, .52f);
        Assert.Equal(0f, peaks[1]);
        Assert.Equal(peaks[0], peaks[2]);
        Assert.Equal(0f, peaks[3]);
    }

    [Fact]
    public void MdxSingleWindowFlushesTheLastSample()
    {
        float[] samples = [0f, .5f];
        using var source = new MemoryStream(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray());
        int written = 0;

        new MdxSeparator().Separate(new StereoTrack(source), _ => { }, block =>
        {
            written += block.Length;
            Assert.InRange(block[1], .50f, .52f);
        });

        Assert.Equal(samples.Length, written);
    }

    [Fact]
    public void PredictionCheckRejectsNonFiniteValuesInEveryLaneAndTail()
    {
        var samples = new float[System.Numerics.Vector<float>.Count + 1];
        Array.Fill(samples, float.MinValue);
        Assert.True(OnnxRuntime.AllFinite(samples));

        foreach (float invalid in new[] { float.NaN, float.NegativeInfinity, float.PositiveInfinity })
        {
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = invalid;
                Assert.False(OnnxRuntime.AllFinite(samples));
                samples[i] = float.MaxValue;
            }
        }
    }

    [Fact]
    public void MdxKeepsStereoImpulsesInPlaceThroughOverlapAndFinalPadding()
    {
        const int step = MdxSeparator.Step;
        var samples = new float[2 * (step * 2 + 23)];
        samples[0] = .75f;
        samples[2 * step + MdxSeparator.Blend + 1] = .75f;
        samples[4 * step - 10] = .75f;
        samples[^1] = .75f;

        using var source = new MemoryStream(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray());
        var result = new List<float>();
        int predictions = 0;

        new MdxSeparator().Separate(new StereoTrack(source), _ => predictions++, block => result.AddRange(block));

        Assert.Equal(3, predictions);
        Assert.Equal(samples.Length, result.Count);

        // Account for UVR compensation and the omitted DC, low and Nyquist bins.
        for (int i = 0; i < samples.Length; i++)
            Assert.InRange(Math.Abs(1.022f * samples[i] - result[i]), 0, .003f);
    }

    [Fact]
    public void RoFormerCanRemoveOnlyTheRightChannelAcrossMirroredEdgesAndOverlaps()
    {
        var samples = new float[2 * (RoFormerSeparator.Window + 17)];

        for (int i = 0; i < samples.Length / 2; i++)
        {
            samples[2 * i] = i % 103 / 103f;
            samples[2 * i + 1] = MathF.Cos(i * .1f);
        }

        using var source = new MemoryStream(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray());
        var result = new List<float>();
        int predictions = 0;

        void RightChannelMask(float[] mask)
        {
            // Each bin stores all complex left frames, then all complex right frames.
            const int channel = Ep317.Frames * 2;
            predictions++;
            Array.Clear(mask);

            for (int right = channel; right < mask.Length; right += 2 * channel)
                for (int i = right; i < right + channel; i += 2)
                    mask[i] = 1;
        }

        new RoFormerSeparator().Separate(new StereoTrack(source), RightChannelMask, block => result.AddRange(block));

        Assert.Equal(4, predictions);
        Assert.Equal(samples.Length, result.Count);

        for (int i = 0; i < samples.Length; i += 2)
        {
            Assert.InRange(Math.Abs(samples[i] - result[i]), 0, 1e-5f);
            Assert.InRange(Math.Abs(result[i + 1]), 0, 1e-5f);
        }
    }

    [Fact]
    public void TransposeKeepsAllFeaturesInTheLastPartialBatch()
    {
        const int width = 3;
        const int batch = 4 * width * Features;
        var source = Enumerable.Range(0, Bands * width * Features).Select(i => (float)i).ToArray();
        var result = new float[source.Length];

        for (int i = 0; i < source.Length; i += batch)
        {
            int length = Math.Min(batch, source.Length - i);
            HostTransformer.Transpose(source.AsSpan(i, length), result, i, width);
        }

        for (int i = 0; i < width * Bands; i++)
        {
            int start = (i % Bands * width + i / Bands) * Features;
            Assert.True(source.AsSpan(start, Features).SequenceEqual(result.AsSpan(i * Features, Features)));
        }
    }

    [Fact]
    public void DirectMLKeepsTheAdapterUntilAllLargeBatchLayoutsHaveFailed()
    {
        var fused = new Backend(Layout.Fused, 2);
        var tiled = new Backend(Layout.Tiled, 2);
        var wide = new Backend(Layout.Wide, 2);

        Assert.Equal(tiled, fused.Next(requireGpu: true));
        Assert.Equal(wide, tiled.Next(requireGpu: true));
        Assert.Equal(new Backend(Layout.Small), wide.Next(requireGpu: true));
    }

    [Fact]
    public void OnlyOptionalAccelerationCanFallBackToCpu()
    {
        var small = new Backend(Layout.Small);
        var parallel = new Backend(Layout.Parallel);
        var cpu = new Backend(Layout.Cpu);

        Assert.Null(small.Next(requireGpu: true));
        Assert.Equal(parallel, small.Next(requireGpu: false));
        Assert.Equal(cpu, parallel.Next(requireGpu: false));
        Assert.Null(cpu.Next(requireGpu: false));
    }
}
