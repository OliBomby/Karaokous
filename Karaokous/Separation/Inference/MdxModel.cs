using Microsoft.ML.OnnxRuntime;

namespace Karaokous.Separation;

/// <summary>Runs MDX as a single convolution graph over four planes of stereo frequency data.</summary>
internal sealed class MdxModel : IPredictionModel
{
    readonly InferenceSession session;
    readonly RunOptions run;

    /// <summary>Opens one MDX session with the thread pool and provider selected for this attempt.</summary>
    public MdxModel(string path, Backend backend)
    {
        using var options = backend.Layout == Layout.Parallel
            ? OnnxRuntime.Independent(OnnxRuntime.WorkerCount(12))
            : OnnxRuntime.Shared(backend.Accelerated ? backend.Adapter : null);

        session = new InferenceSession(path, options);
        run = new RunOptions();
    }

    /// <summary>Replaces all four input planes with the validated instrumental spectrum.</summary>
    public void Predict(float[] spectrum)
    {
        using var input = OrtValue.CreateTensorValueFromMemory(spectrum, MdxSeparator.Shape);
        using var output = session.Run(run, session.InputNames, [input], session.OutputNames);

        OnnxRuntime.CopyPrediction(output[0], MdxSeparator.Shape, spectrum);
    }

    public void Dispose()
    {
        session.Dispose();
        run.Dispose();
    }
}
