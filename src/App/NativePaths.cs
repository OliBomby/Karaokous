using System.Runtime.InteropServices;

namespace Karaoke;

// Prefer the distribution's files. Also recognize standard installations
// when a graphical launcher starts the app without the user's shell PATH.
internal static class NativePaths
{
    static IEnumerable<string> Folders(string kind)
    {
        yield return AppContext.BaseDirectory;
        if (Environment.GetEnvironmentVariable("KARAOKE_NATIVE") is { Length: > 0 } custom)
            yield return Path.GetFullPath(custom);

        if (OperatingSystem.IsMacOS())
        {
            var prefix = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "/opt/homebrew" : "/usr/local";
            if (kind == "bin") yield return Path.Combine(prefix, "opt", "ffmpeg-full", "bin");
            yield return Path.Combine(prefix, kind);
        }
        if (OperatingSystem.IsWindows())
        {
            yield return @"C:\msys64\ucrt64\bin";
            yield return @"C:\msys64\mingw64\bin";
        }
    }

    public static string Tool(string name)
    {
        string file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        return Folders("bin").Select(dir => Path.Combine(dir, file)).FirstOrDefault(File.Exists) ?? file;
    }
}
