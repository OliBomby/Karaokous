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

    static ValueInfoProto[] Grid() =>
        Parts("tile", BandGroups * FrameGroups, Bands / BandGroups, Frames / FrameGroups);

    static ValueInfoProto[] Parts(string name, int count, int rows, int columns) =>
        Enumerable.Range(0, count).Select(i => Float($"{name}_{i}", rows, columns, Features)).ToArray();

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

    static NodeProto Join(ValueInfoProto[] inputs, string output, int axis) => new()
    {
        OpType = "Concat",
        Input = { inputs.Select(x => x.Name) },
        Output = { output },
        Attribute = { Integer("axis", axis) }
    };

    static NodeProto Split(string input, ValueInfoProto[] outputs, int axis) => new()
    {
        OpType = "Split",
        Input = { input },
        Output = { outputs.Select(x => x.Name) },
        Attribute = { Integer("axis", axis), Integer("num_outputs", outputs.Length) }
    };

    static NodeProto Transpose(string input, string output) => new()
    {
        OpType = "Transpose",
        Input = { input },
        Output = { output },
        Attribute = { new AttributeProto
        {
            Name = "perm",
            Type = AttributeProto.Types.AttributeType.Ints,
            Ints = { 1, 0, 2 }
        } }
    };
}
