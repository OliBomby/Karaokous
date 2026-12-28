using System.Runtime.InteropServices;

namespace Karaokous.Separation;

/// <summary>
/// Runs inside a separate copy of the player. A native provider crash or a cancelled
/// inference job cannot take down playback, and all device memory is reclaimed on exit.
/// </summary>
internal static class SeparationWorker
{
    internal const string Command = "--separation-worker";

    /// <summary>Opens the runtime, model and audio streams specified by the parent player.</summary>
    /// <param name="args">Command, model, runtime, weights, input and output paths, and optional GPU flag.</param>
    /// <returns>Zero on success or one after reporting a failure to standard error.</returns>
    public static int Run(string[] args)
    {
        try
        {
            if (args is not [Command, "roformer" or "mdx", _, _, _, _] and
                not [Command, "roformer" or "mdx", _, _, _, _, "--require-gpu"])
                throw new ArgumentException("Run Karaokous --separate with a chart.");

            // The desktop holds the pipe open. Stop even if a driver is busy when the host dies.
            var monitor = new Thread(WatchParent) { IsBackground = true };
            monitor.Start();

            bool roformer = args[1] == "roformer";
            OnnxRuntime.Initialize(args[2]);

            using var model = new PredictionModel(args[3], roformer, requireGpu: args.Length == 7);
            using var input = File.OpenRead(args[4]);
            using var output = File.Create(args[5]);

            Separate(new StereoTrack(input), output, roformer, model);

            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);

            return 1;
        }
    }

    /// <summary>Exits the worker as soon as the parent closes its end of the input pipe.</summary>
    static void WatchParent()
    {
        Console.OpenStandardInput().ReadByte();
        Environment.Exit(1);
    }

    /// <summary>
    /// Writes interleaved stereo samples and reports progress in whole percentages. Checks the final
    /// frame count against the input.
    /// </summary>
    static void Separate(StereoTrack source, Stream destination, bool roformer, IPredictionModel model)
    {
        long written = 0;

        void Write(ReadOnlySpan<float> samples)
        {
            destination.Write(MemoryMarshal.AsBytes(samples));
            written += samples.Length / 2;
            Console.WriteLine($"{100 * written / source.Length}%");
        }

        if (roformer)
            new RoFormerSeparator().Separate(source, model.Predict, Write);
        else
            new MdxSeparator().Separate(source, model.Predict, Write);

        if (written != source.Length)
            throw new InvalidDataException("Incomplete separation.");
    }
}
