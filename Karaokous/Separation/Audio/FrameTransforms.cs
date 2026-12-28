namespace Karaokous.Separation;

/// <summary>Partitions a spectrogram into contiguous frame ranges with private FFT scratch space.</summary>
internal sealed class FrameTransforms<T>
{
    /// <summary>Frame and sample ranges for one worker, each with an exclusive upper bound.</summary>
    readonly record struct Batch(T Transform, int First, int End, int StartSample, int EndSample);

    readonly Batch[] batches;
    readonly int overlap;

    /// <summary>Divides the window among workers and allocates one reusable transform per worker.</summary>
    /// <param name="frames">Number of FFT frames in the window.</param>
    /// <param name="size">Samples per FFT frame, per channel.</param>
    /// <param name="hop">Samples between consecutive frame starts.</param>
    /// <param name="window">Samples per channel to reconstruct.</param>
    /// <param name="padding">Samples before the start of the window in the first FFT frame.</param>
    /// <param name="create">Creates a transform with its own scratch space.</param>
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

    /// <summary>Transforms disjoint ranges of input frames in parallel.</summary>
    /// <param name="analyze">Receives the worker transform, first frame and exclusive end frame.</param>
    public void Analyze(Action<T, int, int> analyze)
    {
        Parallel.For(0, batches.Length, i =>
        {
            var batch = batches[i];
            analyze(batch.Transform, batch.First, batch.End);
        });
    }

    /// <summary>
    /// Recomputes overlapping frames so each worker can accumulate its samples in frame order without
    /// sharing writes.
    /// </summary>
    /// <param name="synthesize">Receives the transform and the half-open frame and sample ranges.</param>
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
