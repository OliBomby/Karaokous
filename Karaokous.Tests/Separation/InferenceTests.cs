using Karaokous.Separation;

namespace Karaokous.Tests;

/// <summary>
/// Optional checks against both pinned model exports. Each test opens its provider
/// directly so a fallback cannot hide an accelerator failure.
/// </summary>
public sealed class InferenceTests
{
    static readonly Lazy<string> Models = new(InitializeRuntime);

    /// <summary>Loads the runtime once for the explicit provider tests and returns the model directory.</summary>
    static string InitializeRuntime()
    {
        string folder = Environment.GetEnvironmentVariable("KARAOKOUS_TEST_MODELS")
            ?? throw new InvalidOperationException("Set KARAOKOUS_TEST_MODELS to your models directory.");

        string library = OperatingSystem.IsWindows() ? "onnxruntime.dll" :
            OperatingSystem.IsMacOS() ? "libonnxruntime.dylib" : "libonnxruntime.so";

        OnnxRuntime.Initialize(Environment.GetEnvironmentVariable("ORT_DYLIB_PATH") ?? Path.Combine(folder, library));

        return folder;
    }

    static string RoFormer => Path.Combine(Models.Value, "bs_roformer_ep317.onnx");
    static string Mdx => Path.Combine(Models.Value, "UVR-MDX-NET-Inst_HQ_3.onnx");

    [Fact(Explicit = true)]
    [Trait("Provider", "CPU")]
    public void SmallBatchesMatchOriginalMask() => CheckGraph(Layout.Cpu);

    [Fact(Explicit = true)]
    [Trait("Provider", "CPU")]
    public void WideBatchesMatchOriginalMask() => CheckGraph(Layout.Wide);

    [Fact(Explicit = true)]
    [Trait("Provider", "CPU")]
    public void TiledGraphMatchesOriginalMask() => CheckGraph(Layout.Tiled);

    [Fact(Explicit = true)]
    [Trait("Provider", "CPU")]
    public void MixedPrecisionGraphMatchesOriginalMask() => CheckGraph(Layout.Fused, tolerance: .01f);

    /// <summary>Checks a graph layout against the sampled reference mask using CPU sessions.</summary>
    static void CheckGraph(Layout layout, float tolerance = .001f)
    {
        using var model = new RoFormerModel(RoFormer, layout, adapter: null);
        var mask = MaskProbe.Run(model, RoFormerSeparator.InputShape);

        Assert.InRange(MaskProbe.RelativeError(mask), 0, tolerance);
    }

    [Fact(Explicit = true)]
    [Trait("Provider", "CPU")]
    public void ParallelRoFormerMatchesFullCpuMask() =>
        CompareRoFormer(new Backend(Layout.Parallel), .0001);

    [Fact(Explicit = true)]
    [Trait("Provider", "CPU")]
    public void ParallelMdxMatchesFullCpuOutput() =>
        CompareMdx(new Backend(Layout.Parallel), .00001);

    [Fact(Explicit = true)]
    [Trait("Provider", "GPU")]
    public void AcceleratedRoFormerMatchesFullCpuMask() =>
        CompareRoFormer(Backend.Preferred(roformer: true), .01);

    [Fact(Explicit = true)]
    [Trait("Provider", "GPU")]
    public void AcceleratedMdxMatchesFullCpuOutput() =>
        CompareMdx(Backend.Preferred(roformer: false), .01);

    /// <summary>Compares every predicted mask value with the reference CPU layout.</summary>
    static void CompareRoFormer(Backend backend, double tolerance)
    {
        Compare(new RoFormerModel(RoFormer, backend), () => new RoFormerModel(RoFormer, new Backend(Layout.Cpu)),
            RoFormerSeparator.InputShape, tolerance);
    }

    /// <summary>Compares all four predicted spectrum planes with the CPU output.</summary>
    static void CompareMdx(Backend backend, double tolerance)
    {
        Compare(new MdxModel(Mdx, backend), () => new MdxModel(Mdx, new Backend(Layout.Cpu)),
            MdxSeparator.Shape, tolerance);
    }

    /// <summary>
    /// Runs the same input through both models in turn and checks the relative error across the
    /// entire prediction.
    /// </summary>
    static void Compare(IPredictionModel model, Func<IPredictionModel> reference, long[] shape, double tolerance)
    {
        // Release the first session before loading a second copy of the large weights.
        float[] actual;

        using (model)
            actual = MaskProbe.Run(model, shape);

        using var cpu = reference();
        var expected = MaskProbe.Run(cpu, shape);
        double error = 0;
        double power = 0;

        for (int i = 0; i < expected.Length; i++)
        {
            double difference = actual[i] - expected[i];
            error += difference * difference;
            power += (double)expected[i] * expected[i];
        }

        Assert.InRange(Math.Sqrt(error / power), 0, tolerance);
    }
}
