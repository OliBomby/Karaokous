using Onnx;
using static Karaokous.Separation.Ep317;
using static Karaokous.Separation.OnnxGraph;

namespace Karaokous.Separation;

/// <summary>
/// Splits a song window into six device-resident tiles. Each transformer reads a
/// full row, attends across the complete sequence, then emits a transposed row
/// for the next axis. Only the tile handles have to move between calls.
/// </summary>
internal static class Tiles
{
    // Five calls per layer pair keep the largest attention matrix under 607 MiB.
    internal const int BandGroups = 2;
    internal const int FrameGroups = 3;

    /// <summary>Describes the shared band-by-frame tile layout at the encoder and decoder boundaries.</summary>
    static ValueInfoProto[] Grid() =>
        Parts("tile", BandGroups * FrameGroups, Bands / BandGroups, Frames / FrameGroups);

    /// <summary>Names equally sized tensors with a complete feature vector in each cell.</summary>
    static ValueInfoProto[] Parts(string name, int count, int rows, int columns) =>
        Enumerable.Range(0, count).Select(i => Float($"{name}_{i}", rows, columns, Features)).ToArray();

    /// <summary>Splits the encoder output first by band and then by frame to populate the grid.</summary>
    public static void SplitEncoder(GraphProto graph)
    {
        var bands = Parts("bands", BandGroups, Bands / BandGroups, Frames);
        var tiles = Grid();

        graph.Output.Clear();
        graph.Output.Add(tiles);
        graph.Node.Add(Split("view", bands, axis: 0));

        foreach (var (row, group) in tiles.Chunk(FrameGroups).Zip(bands))
            graph.Node.Add(Split(group.Name, row, axis: 1));
    }

    /// <summary>Reassembles the tiles and restores the frame-major input expected by the decoder.</summary>
    public static void JoinDecoder(GraphProto graph)
    {
        var bands = Parts("bands", BandGroups, Bands / BandGroups, Frames);
        var tiles = Grid();

        graph.Input.Clear();
        graph.Input.Add(tiles);

        int index = 0;

        foreach (var (row, group) in tiles.Chunk(FrameGroups).Zip(bands))
            graph.Node.Insert(index++, Join(row, group.Name, axis: 1));

        graph.Node.Insert(index++, Join(bands, "joined", axis: 0));
        graph.Node.Insert(index, Transpose("joined", "add_143"));
    }

    /// <summary>Joins a tile row before attention and splits the transposed result along the next axis.</summary>
    public static void WrapTransformer(GraphProto graph, int batch, int width)
    {
        int count = width == Frames ? FrameGroups : BandGroups;
        var inputs = Parts("in_tile", count, batch, width / count);
        var outputs = Parts("out_tile", count, width / count, batch);

        // Replace the activation input only. Layer parameters follow it in first-use order.
        graph.Node.Insert(0, Join(inputs, graph.Input[0].Name, axis: 1));
        graph.Input.RemoveAt(0);

        for (int i = 0; i < inputs.Length; i++)
            graph.Input.Insert(i, inputs[i]);

        graph.Node.Add(Transpose(graph.Output[0].Name, "transposed"));
        graph.Node.Add(Split("transposed", outputs, axis: 0));
        graph.Output.Clear();
        graph.Output.Add(outputs);
    }

    /// <summary>Concatenates adjacent tiles along the specified axis.</summary>
    static NodeProto Join(ValueInfoProto[] inputs, string output, int axis) => new()
    {
        OpType = "Concat",
        Input = { inputs.Select(x => x.Name) },
        Output = { output },
        Attribute = { Integer("axis", axis) }
    };

    /// <summary>Divides an axis evenly among the named output tiles.</summary>
    static NodeProto Split(string input, ValueInfoProto[] outputs, int axis) => new()
    {
        OpType = "Split",
        Input = { input },
        Output = { outputs.Select(x => x.Name) },
        Attribute = { Integer("axis", axis), Integer("num_outputs", outputs.Length) }
    };

    /// <summary>Exchanges the two leading axes while keeping each feature vector intact.</summary>
    static NodeProto Transpose(string input, string output) => new()
    {
        OpType = "Transpose",
        Input = { input },
        Output = { output },
        Attribute =
        {
            new AttributeProto
            {
                Name = "perm",
                Type = AttributeProto.Types.AttributeType.Ints,
                Ints = { 1, 0, 2 }
            }
        }
    };
}
