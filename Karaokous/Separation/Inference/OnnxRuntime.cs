using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;

namespace Karaokous.Separation;

/// <summary>Configures the downloaded runtime inside the worker, before the first ONNX call.</summary>
internal static class OnnxRuntime
{
    /// <summary>
    /// Keep the native libraries loaded for the worker's lifetime. In particular, load
    /// the verified DirectML redistributable before Windows can choose a system copy.
    /// </summary>
    public static void Initialize(string path)
    {
        path = Path.GetFullPath(path);

        if (OperatingSystem.IsWindows())
        {
            string directML = Path.Combine(Path.GetDirectoryName(path)!, "DirectML.dll");

            if (File.Exists(directML))
                NativeLibrary.Load(directML);
        }

        nint runtime = NativeLibrary.Load(path);
        NativeLibrary.SetDllImportResolver(typeof(OrtEnv).Assembly,
            (name, _, _) => name == "onnxruntime" ? runtime : 0);

        using var threads = new OrtThreadingOptions
        {
            GlobalIntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
            GlobalInterOpNumThreads = 1,
            GlobalSpinControl = false
        };

        var options = new EnvironmentCreationOptions { threadOptions = threads, logId = "Karaokous" };
        OrtEnv.CreateInstanceWithOptions(ref options);
    }

    /// <summary>Reserve one logical processor in four for playback and the desktop.</summary>
    public static int WorkerCount(int limit)
    {
        int available = Environment.ProcessorCount;

        return Math.Clamp(available - available / 4, 1, limit);
    }

    /// <summary>Display name of the hardware provider for this platform.</summary>
    public static string Accelerator => OperatingSystem.IsWindows() ? "DirectML" :
        OperatingSystem.IsMacOS() ? "Core ML" : "CUDA";

    /// <summary>Use the shared thread pool for endpoints and CPU operations delegated by a GPU.</summary>
    public static SessionOptions Shared(int? adapter = null)
    {
        var options = new SessionOptions
        {
            EnableMemoryPattern = false,
            EnableCpuMemArena = false,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL
        };

        try
        {
            options.DisablePerSessionThreads();

            if (adapter is int index)
                EnableAccelerator(options, index);

            return options;
        }
        catch
        {
            options.Dispose();
            throw;
        }
    }

    /// <summary>Registers the platform provider after checking that the loaded runtime includes it.</summary>
    static void EnableAccelerator(SessionOptions options, int index)
    {
        string provider = OperatingSystem.IsWindows() ? "DmlExecutionProvider" :
            OperatingSystem.IsMacOS() ? "CoreMLExecutionProvider" : "CUDAExecutionProvider";

        if (!OrtEnv.Instance().GetAvailableProviders().Contains(provider))
            throw new NotSupportedException($"No {Accelerator} provider");

        if (OperatingSystem.IsWindows())
            options.AppendExecutionProvider_DML(index);
        else if (OperatingSystem.IsMacOS())
            options.AppendExecutionProvider_CoreML();
        else
            options.AppendExecutionProvider_CUDA(index);
    }

    /// <summary>Fixed-size CPU batches reuse a private memory arena and do not spin between windows.</summary>
    public static SessionOptions Independent(int threads)
    {
        var options = new SessionOptions { IntraOpNumThreads = threads, EnableMemoryPattern = false };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");

        return options;
    }

    /// <summary>Validate the whole result before overwriting the input, so it remains safe to retry.</summary>
    public static void CopyPrediction(OrtValue output, long[] shape, float[] destination)
    {
        var metadata = output.GetTensorTypeAndShape();

        if (metadata.ElementCount != destination.Length || !metadata.Shape.AsSpan().SequenceEqual(shape))
            throw new InvalidDataException("Unexpected separation output dimensions.");

        var data = output.GetTensorDataAsSpan<float>();

        if (!AllFinite(data))
            throw new InvalidDataException("The separator returned a non-finite value.");

        data.CopyTo(destination);
    }

    /// <summary>Checks complete vectors and any remaining samples for infinities and NaNs.</summary>
    internal static bool AllFinite(ReadOnlySpan<float> data)
    {
        var vectors = MemoryMarshal.Cast<float, Vector<float>>(data);

        // The ordered comparison also rejects NaNs. Some shapes leave a partial vector.
        var infinity = new Vector<float>(float.PositiveInfinity);

        foreach (var values in vectors)
            if (!Vector.LessThanAll(Vector.Abs(values), infinity))
                return false;

        foreach (float sample in data[(vectors.Length * Vector<float>.Count)..])
            if (!float.IsFinite(sample))
                return false;

        return true;
    }
}
