namespace Karaokous.Separation;

/// <summary>Partition one spectrogram into contiguous frame ranges with private FFT scratch space.</summary>
internal sealed class FrameTransforms<T>
{
    readonly record struct Batch(T Transform, int First, int End, int StartSample, int EndSample);

    readonly Batch[] batches;
    readonly int overlap;

    public FrameTransforms(int frames, int size, int hop, int window, int padding, Func<T> create)
    {
        int count = Math.Min(frames, OnnxRuntime.WorkerCount(8));
        batches = new Batch[count];
        overlap = (size - 1) / hop;

        for (int i = 0; i < count; i++)
        {
            int first = i * frames / count;
            int end = (i + 1) * frames / count;
            int startSample = Math.Clamp(first * hop - padding, 0, window);
            int endSample = i + 1 == count ? window : Math.Clamp(end * hop - padding, 0, window);
            batches[i] = new Batch(create(), first, end, startSample, endSample);
        }
    }

    public void Analyze(Action<T, int, int> analyze)
    {
        Parallel.For(0, batches.Length, i =>
        {
            var batch = batches[i];
            analyze(batch.Transform, batch.First, batch.End);
        });
    }

    // Adjacent inverse frames overlap. Recompute just the preceding frames that reach
    // this range, then accumulate in frame order into disjoint sample intervals.
    public void Synthesize(Action<T, int, int, int, int> synthesize)
    {
        Parallel.For(0, batches.Length, i =>
        {
            var batch = batches[i];
            synthesize(batch.Transform, Math.Max(0, batch.First - overlap), batch.End,
                batch.StartSample, batch.EndSample);
        });
    }
}
