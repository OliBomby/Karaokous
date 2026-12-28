using System.Diagnostics;
using System.Globalization;

namespace Karaokous;

/// <summary>Resolves and launches the bundled media programs without going through a shell.</summary>
internal static class MediaTools
{
    // Published builds carry both tools beside the player. A source build
    // can use the same binaries via KARAOKOUS_NATIVE or the developer's PATH.
    static string Tool(string name)
    {
        string file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        string local = Path.Combine(AppContext.BaseDirectory, file);
        if (File.Exists(local)) return local;
        return Environment.GetEnvironmentVariable("KARAOKOUS_NATIVE") is { Length: > 0 } dir
            ? Path.Combine(dir, file) : file;
    }

    public static string Seconds(double time) => time.ToString("0.######", CultureInfo.InvariantCulture);

    public static Process Ffmpeg(params string[] args) =>
        Start("ffmpeg", ["-nostdin", "-v", "error", "-threads", "2", "-filter_threads", "2", .. args]);

    internal static Process Start(string name, string[] args, bool errors = false)
    {
        var info = new ProcessStartInfo(Tool(name))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = errors,
            CreateNoWindow = true
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return Process.Start(info) ?? throw new IOException($"Could not launch {name}");
    }

    public static void Stop(Process p)
    {
        try { if (!p.HasExited) p.Kill(); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) when (p.HasExited) { }
        p.WaitForExit();
    }
}
