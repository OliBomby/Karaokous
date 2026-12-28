namespace Karaokous.Separation;

/// <summary>Replaces one input spectrum with a validated prediction, leaving it intact on failure.</summary>
internal interface IPredictionModel : IDisposable
{
    /// <summary>Validates the prediction before replacing the input so a failed window can be retried.</summary>
    /// <param name="spectrum">Input spectrum overwritten with the backing track or vocal mask on success.</param>
    void Predict(float[] spectrum);
}

/// <summary>Retries the same window on a smaller backend if session loading or inference fails.</summary>
internal sealed class PredictionModel(string weights, bool roformer, bool requireGpu) : IPredictionModel
{
    Backend backend = Backend.Preferred(roformer);
    IPredictionModel? model;

    /// <summary>
    /// Retries the unchanged spectrum on the next eligible backend until a prediction succeeds or the
    /// fallback options run out.
    /// </summary>
    public void Predict(float[] spectrum)
    {
        while (true)
        {
            try
            {
                var active = model ?? Load();
                active.Predict(spectrum);
                return;
            }
            catch (Exception error)
            {
                model?.Dispose();
                model = null;

                if (backend.Next(requireGpu) is not Backend next)
                {
                    if (requireGpu)
                        throw new InvalidOperationException($"GPU required, accelerator failed: {error.Message}", error);

                    throw;
                }

                Console.WriteLine($"{backend.Label} failed ({error.Message}), retrying with {next.Label}");
                backend = next;
            }
        }
    }

    /// <summary>Opens the selected model and checks accelerated RoFormer output against the CPU reference.</summary>
    IPredictionModel Load()
    {
        if (roformer)
        {
            model = new RoFormerModel(weights, backend);

            // The one-time graph rewrite leaves about 670 MiB of temporary buffers.
            // Return those pages before inference. Only the isolated worker pauses.
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

            if (backend.Accelerated)
                MaskProbe.Validate(model);
        }
        else
        {
            model = new MdxModel(weights, backend);
        }

        Console.WriteLine($"Backend: {backend.Label}");

        return model;
    }

    public void Dispose() => model?.Dispose();
}
