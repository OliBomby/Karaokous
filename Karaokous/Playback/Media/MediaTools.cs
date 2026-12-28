using System.Diagnostics;
using System.Globalization;

namespace Karaokous;

/// <summary>Resolves and launches the bundled media programs without going through a shell.</summary>
internal static class MediaTools
{
    /// <summary>
    /// Searches beside the application before using the configured native directory or system
    /// path.
    /// </summary>
    static string Tool(string name)
    {
        string file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        string local = Path.Combine(AppContext.BaseDirectory, file);

        if (File.Exists(local))
            return local;

        return Environment.GetEnvironmentVariable("KARAOKOUS_NATIVE") is { Length: > 0 } dir
            ? Path.Combine(dir, file) : file;
    }

    /// <summary>Formats a seek offset in seconds independently of the current culture.</summary>
    public static string Seconds(double time) => time.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>
    /// Starts a quiet decoder with bounded thread counts and standard output redirected to the
    /// caller.
    /// </summary>
    public static Process Ffmpeg(params string[] args) =>
        Start("ffmpeg", ["-nostdin", "-v", "error", "-threads", "2", "-filter_threads", "2", .. args]);

    /// <summary>Launches a native program with separate arguments and no console window.</summary>
    /// <param name="name">Executable basename without the platform extension.</param>
    /// <param name="args">Arguments in process order, with paths passed as individual elements.</param>
    /// <param name="errors">Whether the caller will read the standard error stream.</param>
    /// <returns>A running process owned by the caller.</returns>
    internal static Process Start(string name, string[] args, bool errors = false)
    {
        var info = new ProcessStartInfo(Tool(name))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = errors,
            CreateNoWindow = true
        };

        foreach (var arg in args)
            info.ArgumentList.Add(arg);

        return Process.Start(info) ?? throw new IOException($"Could not launch {name}");
    }

    /// <summary>
    /// Terminates a decoder and waits for its exit, allowing it to finish concurrently with
    /// cancellation.
    /// </summary>
    public static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill();
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) when (process.HasExited) { }

        process.WaitForExit();
    }
}
