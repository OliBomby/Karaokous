using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using Google.Protobuf;
using Onnx;
using static Karaokous.Separation.OnnxGraph;
using DataType = Onnx.TensorProto.Types.DataType;

namespace Karaokous.Separation;

/// <summary>
/// Splits the pinned BS-RoFormer EP317 export into an encoder, two reusable
/// transformer graphs and a decoder. All twelve layer pairs share the same
/// topology, so only their learned weights change between calls.
/// </summary>
internal sealed class Ep317
{
    internal const int Bands = 62;
    internal const int Frames = RoFormerSeparator.Frames;
    internal const int Features = 512;
    internal const int Layers = 24;
    internal const int Activations = Bands * Frames * Features;

    readonly ModelProto model;
    readonly Dictionary<string, TensorProto> weights;
    readonly Dictionary<string, int> producers = new();

    public Ep317(string path)
    {
        model = ReadModel(path);
        weights = model.Graph.Initializer.ToDictionary(w => w.Name);

        for (int i = 0; i < model.Graph.Node.Count; i++)
            foreach (string output in model.Graph.Node[i].Output)
                producers[output] = i;
    }

    // Parse the large tensor fields directly from a read-only view. Protobuf copies
    // them into owned ByteStrings, so no reference to the mapping escapes this call.
    static unsafe ModelProto ReadModel(string path)
    {
        using var stream = File.OpenRead(path);
        int length = checked((int)stream.Length);
        using var file = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read,
            HandleInheritability.None, leaveOpen: true);
        using var view = file.CreateViewAccessor(0, length, MemoryMappedFileAccess.Read);

        byte* data = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref data);

        try
        {
            return ModelProto.Parser.ParseFrom(new ReadOnlySpan<byte>(data, length));
        }
        finally
        {
            view.SafeMemoryMappedViewHandle.ReleasePointer();
        }
    }

    // These output names are boundaries in the checksum-pinned export. Skip
    // the reshapes between layers because we transpose the batches ourselves.
    NodeProto[] Between(string input, string output)
    {
        int start = input == "input" ? 0 : producers[input] + 1;
        int count = producers[output] + 1 - start;

        return model.Graph.Node.Skip(start).Take(count).ToArray();
    }

    NodeProto[] Layer(int index)
    {
        string input = index == 0 ? "view" : $"view_{index * 8}";
        return Between(input, $"add_{index * 6 + 5}");
    }

    // Preserve first-use order: each layer feeds the reusable graph by position.
    IEnumerable<TensorProto> Weights(NodeProto[] nodes) =>
        nodes.SelectMany(n => n.Input).Distinct().Where(weights.ContainsKey).Select(name => weights[name]);

    static bool IsParameter(TensorProto tensor) =>
        tensor.DataType == (int)DataType.Float && tensor.RawData.Length > sizeof(float)
        && tensor.Name != "einsum" && !tensor.Name.StartsWith("cos_") && !tensor.Name.StartsWith("sin_");

    /// <summary>Returns learned weights in the input order shared by both transformer graphs.</summary>
    public IEnumerable<TensorProto> Parameters(int layer) => Weights(Layer(layer)).Where(IsParameter);

    public byte[] Encoder(bool tiled)
    {
        var nodes = Between("input", "view");
        var graph = new OnnxGraph("encoder");

        graph.Graph.Node.Add(nodes);
        graph.Graph.Input.Add(model.Graph.Input);
        graph.Graph.Output.Add(Float("view", Bands, Frames, Features));
        graph.Graph.Initializer.Add(Weights(nodes));

        if (tiled)
            Tiles.SplitEncoder(graph.Graph);

        return graph.Encode(model);
    }

    public byte[] Decoder(bool tiled)
    {
        var nodes = Between("add_143", "output");
        var graph = new OnnxGraph("decoder");

        graph.Graph.Input.Add(Float("add_143", Frames, Bands, Features));
        graph.Graph.Output.Add(model.Graph.Output);
        graph.Graph.Initializer.Add(Weights(nodes));

        foreach (var node in nodes)
        {
            if (tiled && node.OpType == "Split")
                SplitGate(graph, node);
            else
                graph.Graph.Node.Add(node);
        }

        if (tiled)
            Tiles.JoinDecoder(graph.Graph);

        return graph.Encode(model);
    }

    // A few DirectML drivers return the wrong halves of the decoder's gate.
    // The bias length tells us the exact boundary between signal and gate.
    void SplitGate(OnnxGraph graph, NodeProto split)
    {
        string input = split.Input.Single();
        var projection = model.Graph.Node[producers[input]];
        long width = weights[projection.Input[1]].Dims[0];

        if (width <= 0 || width % 2 != 0 || split.Output.Count != 2)
            throw new InvalidDataException("Invalid EP317 decoder gate.");

        graph.SliceFeatures(input, split.Output.ToArray(), width / 2);
    }

    /// <summary>Builds one transformer for either the time or the frequency axis.</summary>
    public byte[] Transformer(bool time, int batch, Layout layout)
    {
        int width = time ? Frames : Bands;
        var nodes = Layer(time ? 0 : 1);
        var tensors = Weights(nodes);

        if (layout is Layout.Fused or Layout.Parallel)
        {
            var parameters = tensors.Where(IsParameter).ToArray();
            var fused = new FusedTransformer(batch, width, layout == Layout.Fused);

            return fused.Build(parameters, weights).Encode(model, fused: true);
        }

        string output = time ? "add_5" : "add_11";
        var graph = new OnnxGraph(output);
        graph.Graph.Node.Add(nodes);
        graph.Graph.Input.Add(Float(time ? "view" : "view_8", batch, width, Features));
        graph.Graph.Output.Add(Float(output, batch, width, Features));

        foreach (var tensor in tensors)
        {
            if (IsParameter(tensor))
                graph.Graph.Input.Add(Float(tensor.Name, tensor.Dims.ToArray()));
            else
                graph.Graph.Initializer.Add(ResizeBatch(tensor, time ? Bands : Frames, batch));
        }

        if (layout == Layout.Tiled)
            Tiles.WrapTransformer(graph.Graph, batch, width);

        return graph.Encode(model);
    }

    // Expand and Reshape constants encode the independent batch size in their first dimension.
    static TensorProto ResizeBatch(TensorProto tensor, int rows, int batch)
    {
        if (tensor.DataType != (int)DataType.Int64 || tensor.RawData.Length < sizeof(long) ||
            BinaryPrimitives.ReadInt64LittleEndian(tensor.RawData.Span) != rows)
            return tensor;

        var resized = tensor.Clone();
        var bytes = tensor.RawData.ToByteArray();
        BinaryPrimitives.WriteInt64LittleEndian(bytes, batch);
        resized.RawData = ByteString.CopyFrom(bytes);

        return resized;
    }
}
