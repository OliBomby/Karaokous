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
