using System.Text.Json;

namespace Karaokous;

internal static class Storage
{
    public static string UserProfile { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static string Home { get; set; } = Environment.GetEnvironmentVariable("KARAOKOUS_HOME") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Karaokous");

    public static T Load<T>(string file) where T : new()
    {
        try
        {
            using var stream = File.OpenRead(Path.Combine(Home, file));
            return JsonSerializer.Deserialize<T>(stream) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            if (e is JsonException) Console.Error.WriteLine($"{file}: {e.Message}");
            return new();
        }
    }

    public static void Save<T>(string file, T contents)
    {
        Directory.CreateDirectory(Home);
        var path = Path.Combine(Home, file);
        var temp = path + ".tmp";
        using (var stream = File.Create(temp)) JsonSerializer.Serialize(stream, contents);
        File.Move(temp, path, true);
    }
}

// These numbers are part of settings.json. Keep existing values stable.
internal enum VideoBars { Black = 0, Background = 1, Darkened = 2, Blurred = 3 }

internal sealed class Settings
{
    public string Theme { get; set; } = "default";
    public string[] Folders { get; set; } = [];
    public bool ShowHiddenFolders { get; set; }

    public string Output { get; set; } = "";
    public int Volume { get; set; } = 80;
    public bool Preview { get; set; } = true;
    public bool Normalize { get; set; } = true;
    public bool WriteTags { get; set; }
    public bool MutedVocals { get; set; }
    public bool Suppress { get; set; }

    public bool Centered { get; set; }
    public bool Wrap { get; set; } = true;
    public bool Shadow { get; set; } = true;
    public bool Progressive { get; set; } = true;

    public bool Autoplay { get; set; }
    public bool Fullscreen { get; set; }
    public int Monitor { get; set; }
    public int VideoDelayMs { get; set; }
    public bool Video { get; set; } = true;
    public int Bars { get; set; } = (int)VideoBars.Blurred;

    public bool Roformer { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool RequireGpu { get; set; }

    // Only the desktop retries on the next port when the default is busy.
    public const int DefaultPort = 8000;
    public int Port { get; set; } = DefaultPort;
    public bool Lan { get; set; }
    public string Url { get; set; } = "";

    // The idle timeout is in seconds. The confirmation horizon is in minutes.
    public int Timeout { get; set; } = 15;
    public int Horizon { get; set; } = 8;

    public Dictionary<string, int> Gaps { get; set; } = [];
    public Dictionary<string, int> Plays { get; set; } = [];
    public HashSet<string> Broken { get; set; } = [];
    public HashSet<string> Favorites { get; set; } = [];

    public void Save() => Storage.Save("settings.json", this);
}

internal static class Assets
{
    static readonly string Root = Environment.GetEnvironmentVariable("KARAOKOUS_DATA") ??
        Path.Combine(AppContext.BaseDirectory, "data");

    // Look up each asset separately so a custom theme can replace just one file.
    public static IEnumerable<string> Folders(string theme)
    {
        if (Path.GetFileName(theme) == theme && theme is not ("." or ".."))
        {
            yield return Path.Combine(Storage.Home, "themes", theme);
            yield return Path.Combine(Root, "themes", theme);
        }

        yield return Path.Combine(Root, "themes", "default");
        yield return Root;
    }

    public static string[] Themes() => new[] { Storage.Home, Root }
        .Select(p => Path.Combine(p, "themes")).Where(Directory.Exists)
        .SelectMany(p => Directory.GetDirectories(p)).Select(p => Path.GetFileName(p))
        .Distinct().Order().ToArray();

    public static string? Find(string theme, string name) =>
        Folders(theme).Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);

    public static IEnumerable<string> Files(string theme, string folder) =>
        Folders(theme).Select(d => Path.Combine(d, folder)).Where(Directory.Exists)
            .SelectMany(d => Directory.GetFiles(d)).Distinct();
}
