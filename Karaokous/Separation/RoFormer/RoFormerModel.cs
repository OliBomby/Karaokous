using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Onnx;
using static Karaokous.Separation.Ep317;
using static Karaokous.Separation.Tiles;

namespace Karaokous.Separation;

/// <summary>
/// Reuses four ONNX graphs across all song windows. Each pair of transformer
/// layers attends first across time, then across frequency.
/// </summary>
internal sealed class RoFormerModel : IPredictionModel
{
    readonly Stack<IDisposable> resources = new();
    readonly RunOptions run;
    readonly InferenceSession encoder;
    readonly InferenceSession decoder;
    readonly InferenceSession[] time;
    readonly InferenceSession[] frequency;
    readonly OrtValue[][] parameters = new OrtValue[Layers][];

    readonly HostTransformer? host;
    readonly OrtMemoryInfo? memory;
    readonly int bandBatch;
    readonly int frameBatch;

    /// <summary>Creates the four graph stages for the selected backend and adapter.</summary>
    public RoFormerModel(string path, Backend backend)
        : this(path, backend.Layout, backend.Accelerated ? backend.Adapter : null) { }

    /// <summary>Builds the graph sessions and pins the layer weights for the selected layout.</summary>
    /// <param name="path">Path to the pinned EP317 model.</param>
    /// <param name="layout">Batch sizes, graph construction and execution strategy.</param>
    /// <param name="adapter">Accelerator index, or null to use CPU sessions.</param>
    internal RoFormerModel(string path, Layout layout, int? adapter)
    {
        (bandBatch, frameBatch) = layout switch
        {
            Layout.Parallel => (1, 3),
            Layout.Fused or Layout.Tiled or Layout.Wide => (Bands / BandGroups, Frames / FrameGroups),
            _ => (4, 89)
        };

        bool tiled = layout is Layout.Fused or Layout.Tiled;
        int workers = layout == Layout.Parallel ? OnnxRuntime.WorkerCount(8) : 1;

        using var cpu = OnnxRuntime.Shared();
        using var device = layout == Layout.Parallel ? OnnxRuntime.Independent(1) : OnnxRuntime.Shared(adapter);
        var endpoints = tiled ? device : cpu;

        try
        {
            run = Own(new RunOptions());
            var export = new Ep317(path);

            encoder = Own(new InferenceSession(export.Encoder(tiled), endpoints));
            decoder = Own(new InferenceSession(export.Decoder(tiled), endpoints));
            time = Sessions(export.Transformer(true, bandBatch, layout), device, workers);
            frequency = Sessions(export.Transformer(false, frameBatch, layout), device, workers);

            for (int layer = 0; layer < Layers; layer++)
                parameters[layer] = export.Parameters(layer).Select(BindParameter).ToArray();

            if (tiled)
                memory = adapter == null ? OrtMemoryInfo.DefaultInstance :
                    Own(new OrtMemoryInfo("DML", OrtAllocatorType.DeviceAllocator, 0, OrtMemType.Default));
            else
                host = new HostTransformer();
        }
        catch
        {
            // Loading a large graph can exhaust a driver's memory. Release every
            // successful allocation before the caller tries the next layout.
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Registers a resource for disposal in reverse construction order, including on startup failure.
    /// </summary>
    T Own<T>(T resource) where T : IDisposable
    {
        resources.Push(resource);

        return resource;
    }

    /// <summary>
    /// Pins the model's weight bytes for a tensor without copying them. The resource stack releases
    /// the tensor before its pin.
    /// </summary>
    unsafe OrtValue BindParameter(TensorProto tensor)
    {
        var bytes = tensor.RawData.Memory;
        var pin = Own(bytes.Pin());

        return Own(OrtValue.CreateTensorValueWithData(OrtMemoryInfo.DefaultInstance,
            TensorElementType.Float, tensor.Dims.ToArray(), (nint)pin.Pointer, bytes.Length));
    }

    /// <summary>Creates a separate session for each worker sharing the same transformer graph.</summary>
    InferenceSession[] Sessions(byte[] graph, SessionOptions options, int workers) =>
        Enumerable.Range(0, workers).Select(_ => Own(new InferenceSession(graph, options))).ToArray();

    /// <summary>Replaces the input spectrum with a validated vocal mask using host or device buffers.</summary>
    public void Predict(float[] spectrum)
    {
        using var input = OrtValue.CreateTensorValueFromMemory(spectrum, RoFormerSeparator.InputShape);

        if (host != null)
            RunOnHost(host, input, spectrum);
        else
            RunTiled(memory!, input, spectrum);
    }

    /// <summary>
    /// Alternates time and frequency attention in host memory and passes the final frame-major tensor
    /// to the decoder.
    /// </summary>
    void RunOnHost(HostTransformer buffers, OrtValue input, float[] spectrum)
    {
        buffers.Encode(encoder, run, input);

        for (int i = 0; i < Layers; i++)
        {
            if (i % 2 == 0)
                buffers.Apply(time, run, parameters[i], bandBatch, Frames, last: false);
            else
                buffers.Apply(frequency, run, parameters[i], frameBatch, Bands, last: i == Layers - 1);
        }

        using var encoded = buffers.DecoderInput();
        Decode([encoded], spectrum);
    }

    /// <summary>Keeps activations on the device, releasing each tile grid once the next layer has read it.</summary>
    void RunTiled(OrtMemoryInfo device, OrtValue input, float[] spectrum)
    {
        var grid = TileGrid.Run(encoder, run, device, [input], groups: 1, []);

        try
        {
            for (int i = 0; i < Layers; i++)
            {
                var next = i % 2 == 0
                    ? TileGrid.Run(time[0], run, device, grid.Values, BandGroups, parameters[i])
                    : TileGrid.Run(frequency[0], run, device, grid.Values, FrameGroups, parameters[i]);

                grid.Dispose();
                grid = next;
            }

            Decode(grid.Values, spectrum);
        }
        finally
        {
            grid.Dispose();
        }
    }

    /// <summary>
    /// Joins the final activations into a vocal mask and validates it before overwriting the
    /// spectrum.
    /// </summary>
    void Decode(OrtValue[] inputs, float[] spectrum)
    {
        using var output = decoder.Run(run, decoder.InputNames, inputs, decoder.OutputNames);
        OnnxRuntime.CopyPrediction(output[0], RoFormerSeparator.OutputShape, spectrum);
    }

    public void Dispose()
    {
        while (resources.TryPop(out var resource))
            resource.Dispose();
    }
}
