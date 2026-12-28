using System.Runtime.InteropServices;
using Google.Protobuf;
using Onnx;
using DataType = Onnx.TensorProto.Types.DataType;
using AttributeType = Onnx.AttributeProto.Types.AttributeType;

namespace Karaokous.Separation;

/// <summary>Builds one of the four small ONNX programs used to run EP317.</summary>
internal sealed class OnnxGraph(string name)
{
    internal GraphProto Graph { get; } = new() { Name = name };

    /// <summary>Names a float32 tensor at a boundary between sessions.</summary>
    internal static ValueInfoProto Float(string name, params long[] dimensions)
    {
        var shape = new TensorShapeProto();

        foreach (long size in dimensions)
            shape.Dim.Add(new TensorShapeProto.Types.Dimension { DimValue = size });

        return new ValueInfoProto
        {
            Name = name,
            Type = new TypeProto
            {
                TensorType = new TypeProto.Types.Tensor { ElemType = (int)DataType.Float, Shape = shape }
            }
        };
    }

    /// <summary>Serializes only this subgraph and the operator versions it needs.</summary>
    public byte[] Encode(ModelProto source, bool fused = false)
    {
        var model = new ModelProto { IrVersion = source.IrVersion, Graph = Graph };
        model.OpsetImport.Add(source.OpsetImport);

        if (fused)
            model.OpsetImport.Add(new OperatorSetIdProto { Domain = "com.microsoft", Version = 1 });

        return model.ToByteArray();
    }

    internal static AttributeProto Integer(string name, long value) =>
        new() { Name = name, I = value, Type = AttributeType.Int };

    public void Op(string op, string[] inputs, string output, params AttributeProto[] attributes)
    {
        Graph.Node.Add(new NodeProto
        {
            OpType = op,
            Domain = op is "MultiHeadAttention" or "Gelu" ? "com.microsoft" : "",
            Input = { inputs },
            Output = { output },
            Attribute = { attributes }
        });
    }

    public void Cast(string input, string output, DataType type) =>
        Op("Cast", [input], output, Integer("to", (int)type));

    public void Integers(string name, params long[] values) =>
        Constant(name, DataType.Int64, MemoryMarshal.AsBytes(values.AsSpan()), [values.Length]);

    public void Floats(string name, ReadOnlySpan<float> values, params long[] shape) =>
        Constant(name, DataType.Float, MemoryMarshal.AsBytes(values), shape);

    void Constant(string name, DataType type, ReadOnlySpan<byte> bytes, long[] dimensions)
    {
        Graph.Initializer.Add(new TensorProto
        {
            Name = name,
            DataType = (int)type,
            Dims = { dimensions },
            RawData = ByteString.CopyFrom(bytes)
        });
    }

    /// <summary>Splits the final feature axis explicitly, avoiding incorrect DirectML gate splits.</summary>
    public void SliceFeatures(string input, string[] outputs, long size)
    {
        string axis = $"{input}_axis";
        string start = $"{input}_start";
        Integers(axis, 2);
        Integers(start, 0);

        for (int i = 0; i < outputs.Length; i++)
        {
            string end = $"{outputs[i]}_end";
            Integers(end, (i + 1) * size);
            Op("Slice", [input, start, end, axis], outputs[i]);
            start = end;
        }
    }
}
