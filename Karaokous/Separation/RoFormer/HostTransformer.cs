using Microsoft.ML.OnnxRuntime;
using static Karaokous.Separation.Ep317;

namespace Karaokous.Separation;

/// <summary>
/// Runs attention in independent batches for CPU and host-transfer backends.
/// The two activation buffers swap roles after each layer and survive across windows.
/// </summary>
internal sealed class HostTransformer
{
    float[] current = GC.AllocateUninitializedArray<float>(Activations, pinned: true);
    float[] next = GC.AllocateUninitializedArray<float>(Activations, pinned: true);

    /// <summary>Writes the encoder output directly into the reusable band-major activation buffer.</summary>
    public void Encode(InferenceSession encoder, RunOptions run, OrtValue input)
    {
        using var output = OrtValue.CreateTensorValueFromMemory(current, [Bands, Frames, Features]);

        encoder.Run(run, encoder.InputNames, [input], encoder.OutputNames, [output]);
    }

    /// <summary>Exposes the final frame-major tensor to the CPU decoder without a copy.</summary>
    public OrtValue DecoderInput() =>
        OrtValue.CreateTensorValueFromMemory(current, [Frames, Bands, Features]);

    /// <summary>
    /// Distributes a layer across the worker sessions and swaps the activation buffers once all
    /// batches have completed.
    /// </summary>
    /// <param name="sessions">One session per worker for the current attention axis.</param>
    /// <param name="run">Run options shared across the worker sessions.</param>
    /// <param name="weights">Layer parameters in graph input order, after the activation tensor.</param>
    /// <param name="batch">Rows per inference call, including any padding in the final batch.</param>
    /// <param name="width">Feature vectors per row along the current axis.</param>
    /// <param name="last">Keeps the final output in frame order for the decoder when true.</param>
    public void Apply(InferenceSession[] sessions, RunOptions run, OrtValue[] weights,
        int batch, int width, bool last)
    {
        int batchSize = batch * width * Features;
        int cursor = -batchSize;

        if (sessions.Length == 1)
            ProcessBatches(0);
        else
            Parallel.For(0, sessions.Length, ProcessBatches);

        (current, next) = (next, current);

        void ProcessBatches(int worker)
        {
            var session = sessions[worker];
            long[] shape = [batch, width, Features];
            OrtValue[] inputs = [null!, .. weights];

            // Each worker owns a session and writes disjoint rows of the next tensor.
            // Claim batches dynamically so a slower worker never holds up a full queue.
            while (true)
            {
                int start = Interlocked.Add(ref cursor, batchSize);

                if (start >= Activations)
                    return;

                int length = Math.Min(batchSize, Activations - start);
                var data = current.AsMemory(start, length);

                // The session expects a fixed shape even for a partial final batch.
                if (length < batchSize)
                {
                    var padded = new float[batchSize];
                    data.CopyTo(padded);
                    data = padded;
                }

                using var input = OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance, data, shape);
                inputs[0] = input;

                using var output = session.Run(run, session.InputNames, inputs, session.OutputNames);
                var values = output[0].GetTensorDataAsSpan<float>()[..length];

                // Only intermediate layers switch between time and frequency.
                if (last)
                    values.CopyTo(next.AsSpan(start));
                else
                    Transpose(values, next, start, width);
            }
        }
    }

    /// <summary>
    /// Exchanges the frame and band axes without disturbing each 512-feature vector.
    /// The caller trims the final batch so padded rows never reach the next layer.
    /// </summary>
    /// <param name="batch">Contiguous feature vectors with any padded rows removed.</param>
    /// <param name="destination">Full output tensor with the band and frame axes exchanged.</param>
    /// <param name="start">Offset in floats of this batch in the untransposed tensor.</param>
    /// <param name="width">Number of vectors per source row.</param>
    internal static void Transpose(ReadOnlySpan<float> batch, Span<float> destination, int start, int width)
    {
        int rows = destination.Length / (width * Features);

        for (int offset = 0; offset < batch.Length; offset += Features)
        {
            int vector = (start + offset) / Features;
            int target = vector % width * rows + vector / width;

            batch.Slice(offset, Features).CopyTo(destination[(target * Features)..]);
        }
    }
}
