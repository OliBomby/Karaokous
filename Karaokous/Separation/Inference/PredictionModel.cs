namespace Karaokous.Separation;

/// <summary>Replaces one input spectrum with a validated prediction, leaving it intact on failure.</summary>
internal interface IPredictionModel : IDisposable
{
    void Predict(float[] spectrum);
}

/// <summary>Retries the same window on a smaller backend if session loading or inference fails.</summary>
internal sealed class PredictionModel(string weights, bool roformer, bool requireGpu) : IPredictionModel
{
    Backend backend = Backend.Preferred(roformer);
    IPredictionModel? model;

    public void Predict(float[] spectrum)
    {
        while (true)
        {
            try
            {
                if (model == null)
                {
                    model = roformer ? new RoFormerModel(weights, backend) : new MdxModel(weights, backend);

                    if (roformer && backend.Accelerated)
                        MaskProbe.Validate(model);

                    Console.WriteLine($"Backend: {backend.Label}");
                }

                model.Predict(spectrum);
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

    public void Dispose() => model?.Dispose();
}
