using System.Runtime.InteropServices;
using Onnx;
using static Karaokous.Separation.Ep317;
using static Karaokous.Separation.OnnxGraph;
using DataType = Onnx.TensorProto.Types.DataType;

namespace Karaokous.Separation;

/// <summary>
/// Replaces EP317's attention subgraph with ONNX Runtime's fused attention kernel.
/// Large DirectML adapters use half precision for the projections, while normalization
/// and residual sums stay in full precision. The parallel CPU path uses float throughout.
/// </summary>
internal sealed class FusedTransformer(int batch, int width, bool tiled)
{
    const int Heads = 8;
    const int HeadSize = Features / Heads;

    readonly OnnxGraph graph = new("EP317");
    readonly DataType precision = tiled ? DataType.Float16 : DataType.Float;

    /// <summary>
    /// Builds one reusable attention and feed-forward layer with optional tiled inputs and outputs.
    /// </summary>
    public OnnxGraph Build(TensorProto[] parameters, Dictionary<string, TensorProto> weights)
    {
        graph.Graph.Input.Add(Float("x", batch, width, Features));
        graph.Graph.Output.Add(Float("y", batch, width, Features));

        AddParameters(parameters);
        AddConstants(weights);
        Attention();
        FeedForward();

        if (tiled)
            Tiles.WrapTransformer(graph.Graph, batch, width);

        return graph;
    }

    /// <summary>
    /// Binds the ten learned tensors in first-use order on both axes. Normalization weights stay in
    /// full precision.
    /// </summary>
    void AddParameters(TensorProto[] parameters)
    {
        string[] names = [
            "attention_gamma", "qkv_w", "gate_w", "gate_b", "out_w",
            "ff_gamma", "up_w", "up_b", "down_w", "down_b"
        ];

        if (parameters.Length != names.Length)
            throw new InvalidDataException("Unexpected EP317 layer parameters.");

        foreach (var (name, tensor) in names.Zip(parameters))
        {
            bool convert = tiled && !name.EndsWith("_gamma");
            string input = convert ? $"{name}_full" : name;
            graph.Graph.Input.Add(Float(input, tensor.Dims.ToArray()));

            if (convert)
                graph.Cast(input, name, precision);
        }
    }

    /// <summary>Defines the tensor shapes, normalization constants and rotation tables shared by the layer.</summary>
    void AddConstants(Dictionary<string, TensorProto> weights)
    {
        graph.Integers("last", -1);
        graph.Integers("flat", batch, width, Features);
        graph.Integers("heads", batch, width, Heads, HeadSize);
        graph.Integers("gates", batch, width, Heads, 1);
        graph.Integers("swap", Enumerable.Range(0, HeadSize).Select(i => (long)(i ^ 1)).ToArray());

        graph.Floats("scale", [MathF.Sqrt(Features)]);
        graph.Floats("epsilon", [1e-12f]);

        AddRotaryTable(weights, "cos");
        AddRotaryTable(weights, "sin");
    }

    /// <summary>
    /// Expands one angle per feature pair for time attention. Frequency tables are already expanded.
    /// Each sine pair includes the sign of the rotation.
    /// </summary>
    void AddRotaryTable(Dictionary<string, TensorProto> weights, string name)
    {
        bool time = width == Frames;
        bool sine = name == "sin";
        var source = weights[time ? "einsum" : $"{name}_2"];
        var values = MemoryMarshal.Cast<byte, float>(source.RawData.Span);
        var table = new float[width * HeadSize];

        if (values.Length * (time ? 2 : 1) != table.Length)
            throw new InvalidDataException("Invalid EP317 rotary table.");

        for (int i = 0; i < table.Length; i++)
        {
            float value = time ? values[i / 2] : values[i];

            if (time)
                value = sine ? MathF.Sin(value) : MathF.Cos(value);

            table[i] = sine && i % 2 == 0 ? -value : value;
        }

        graph.Floats($"{name}_full", table, width, 1, HeadSize);
        graph.Cast($"{name}_full", name, precision);
    }

    /// <summary>Clamps silent frames before division and computes a single scale per feature vector.</summary>
    void Normalize(string input, string gamma, string output)
    {
        graph.Op("ReduceL2", [input, "last"], $"{output}_norm");
        graph.Op("Clip", [$"{output}_norm", "epsilon"], $"{output}_length");
        graph.Op("Div", ["scale", $"{output}_length"], $"{output}_factor");
        graph.Op("Mul", [input, $"{output}_factor"], $"{output}_scaled");
        graph.Op("Mul", [$"{output}_scaled", gamma], $"{output}_full");
        graph.Cast($"{output}_full", output, precision);
    }

    /// <summary>Rotates adjacent feature pairs in each attention head and restores the flat feature axis.</summary>
    void Rotate(string input, string output)
    {
        graph.Op("Reshape", [input, "heads"], $"{input}_heads");
        graph.Op("Gather", [$"{input}_heads", "swap"], $"{input}_swap", Integer("axis", 3));
        graph.Op("Mul", [$"{input}_heads", "cos"], $"{input}_cos");
        graph.Op("Mul", [$"{input}_swap", "sin"], $"{input}_sin");
        graph.Op("Add", [$"{input}_cos", $"{input}_sin"], $"{input}_sum");
        graph.Op("Reshape", [$"{input}_sum", "flat"], output);
    }

    /// <summary>Applies rotary attention and per-head gates before adding the input residual.</summary>
    void Attention()
    {
        Normalize("x", "attention_gamma", "a");
        graph.Op("MatMul", ["a", "qkv_w"], "qkv");
        graph.SliceFeatures("qkv", ["q", "k", "v"], Features);
        Rotate("q", "query");
        Rotate("k", "key");

        graph.Op("MultiHeadAttention", ["query", "key", "v"], "attention", Integer("num_heads", Heads));
        graph.Op("Reshape", ["attention", "heads"], "per_head");

        graph.Op("MatMul", ["a", "gate_w"], "logits");
        graph.Op("Add", ["logits", "gate_b"], "biased");
        graph.Op("Sigmoid", ["biased"], "prob");
        graph.Op("Reshape", ["prob", "gates"], "gate");
        graph.Op("Mul", ["per_head", "gate"], "gated");

        graph.Op("Reshape", ["gated", "flat"], "merged");
        graph.Op("MatMul", ["merged", "out_w"], "projection");
        graph.Cast("projection", "delta", DataType.Float);
        graph.Op("Add", ["delta", "x"], "residual");
    }

    /// <summary>
    /// Projects the normalized residual through the hidden layer and adds the result in full
    /// precision.
    /// </summary>
    void FeedForward()
    {
        Normalize("residual", "ff_gamma", "ff");
        graph.Op("MatMul", ["ff", "up_w"], "up");
        graph.Op("Add", ["up", "up_b"], "hidden");
        graph.Op("Gelu", ["hidden"], "activated");
        graph.Op("MatMul", ["activated", "down_w"], "down");
        graph.Op("Add", ["down", "down_b"], "branch");
        graph.Cast("branch", "update", DataType.Float);
        graph.Op("Add", ["update", "residual"], "y");
    }
}
