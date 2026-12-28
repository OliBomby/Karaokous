using Microsoft.ML.OnnxRuntime;

namespace Karaokous.Separation;

/// <summary>
/// Owns the device tensors for one layer. Bind the weights once per layer,
/// leave the results on the device and pass their handles to the next session.
/// </summary>
internal sealed class TileGrid : IDisposable
{
    readonly List<IDisposableReadOnlyCollection<OrtValue>> rows = [];

    public OrtValue[] Values { get; }

    TileGrid(int count) => Values = new OrtValue[count];

    /// <summary>
    /// The encoder emits the complete grid in one call. Each subsequent layer
    /// processes two or three rows and hands its columns to the next layer as rows.
    /// </summary>
    public static TileGrid Run(InferenceSession session, RunOptions run, OrtMemoryInfo memory,
        OrtValue[] tiles, int groups, OrtValue[] weights)
    {
        using var binding = session.CreateIoBinding();
        int columns = tiles.Length / groups;

        for (int i = 0; i < weights.Length; i++)
            binding.BindInput(session.InputNames[columns + i], weights[i]);

        var result = new TileGrid(groups * session.OutputNames.Count);

        try
        {
            for (int row = 0; row < groups; row++)
            {
                for (int col = 0; col < columns; col++)
                    binding.BindInput(session.InputNames[col], tiles[row * columns + col]);

                binding.ClearBoundOutputs();
                foreach (string output in session.OutputNames)
                    binding.BindOutputToDevice(output, memory);

                var outputs = session.RunWithBoundResults(run, binding);
                result.rows.Add(outputs);

                for (int col = 0; col < outputs.Count; col++)
                    result.Values[col * groups + row] = outputs[col];
            }

            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var row in rows)
            row.Dispose();
    }
}
