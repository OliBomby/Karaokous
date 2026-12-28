namespace Karaokous.Separation;

/// <summary>
/// Fused and tiled layouts keep transformer activations on DirectML. Wide uses the
/// same batch sizes with CPU endpoints. Small reduces memory on all accelerators.
/// </summary>
internal enum Layout { Fused, Tiled, Wide, Small, Parallel, Cpu }

/// <summary>One attempt in the fallback sequence for a single separation job.</summary>
internal readonly record struct Backend(Layout Layout, int Adapter = 0)
{
    /// <summary>Whether this attempt requires a hardware execution provider.</summary>
    public bool Accelerated => Layout is not (Layout.Cpu or Layout.Parallel);

    /// <summary>Backend name reported in the worker log.</summary>
    public string Label => Layout switch
    {
        Layout.Fused => "DirectML (GPU, mixed precision)",
        Layout.Tiled => "DirectML (GPU, tiled)",
        Layout.Wide => "DirectML (GPU, large batches)",
        Layout.Small => $"{OnnxRuntime.Accelerator} (GPU, small batches)",
        Layout.Parallel => "CPU, parallel",
        _ => "CPU"
    };

    /// <summary>Only EP317 has a special path for large Windows GPUs.</summary>
    public static Backend Preferred(bool roformer)
    {
        if (roformer && OperatingSystem.IsWindows())
        {
            try
            {
                if (DirectML.PreferredAdapter() is int adapter)
                    return new(Layout.Fused, adapter);
            }
            catch (Exception error)
            {
                Console.WriteLine($"Could not query video memory ({error.Message}). Trying the default adapter.");
            }
        }

        return new(Layout.Small);
    }

    /// <summary>Keep the selected adapter until the large-batch layouts are exhausted.</summary>
    public Backend? Next(bool requireGpu) => Layout switch
    {
        Layout.Fused => new(Layout.Tiled, Adapter),
        Layout.Tiled => new(Layout.Wide, Adapter),
        Layout.Wide => new(Layout.Small),
        Layout.Small when !requireGpu => new(Layout.Parallel),
        Layout.Parallel when !requireGpu => new(Layout.Cpu),
        _ => null
    };
}
