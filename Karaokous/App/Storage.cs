using System.Text.Json;

namespace Karaokous;

/// <summary>Reads and writes profile files under the current Karaokous home directory.</summary>
internal static class Storage
{
    /// <summary>
    /// Operating system home directory used as the starting point for the folder picker.
    /// </summary>
    public static string UserProfile { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>
    /// Profile directory used for settings, persistent caches and personal theme overrides.
    /// </summary>
    public static string Home { get; set; } = Environment.GetEnvironmentVariable("KARAOKOUS_HOME") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Karaokous");

    /// <summary>
    /// Reads a profile value, falling back to a new instance when saved data is unavailable.
    /// </summary>
    /// <typeparam name="T">Profile type with a constructor that supplies default values.</typeparam>
    /// <param name="file">Filename relative to the profile directory.</param>
    /// <returns>The saved value, or a new instance if the file is missing, unreadable or invalid.</returns>
    public static T Load<T>(string file) where T : new()
    {
        try
        {
            using var stream = File.OpenRead(Path.Combine(Home, file));
            return JsonSerializer.Deserialize<T>(stream) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            if (e is JsonException)
                Console.Error.WriteLine($"{file}: {e.Message}");

            return new();
        }
    }

    /// <summary>Writes the new JSON before replacing the previous profile file.</summary>
    /// <typeparam name="T">Type used to serialize the profile data.</typeparam>
    /// <param name="file">Filename relative to the profile directory.</param>
    /// <param name="contents">Value to serialize.</param>
    /// <param name="options">Optional serializer settings for this file.</param>
    public static void Save<T>(string file, T contents, JsonSerializerOptions? options = null)
    {
        Directory.CreateDirectory(Home);

        var path = Path.Combine(Home, file);
        var temp = path + ".tmp";

        using (var stream = File.Create(temp))
            JsonSerializer.Serialize(stream, contents, options);

        File.Move(temp, path, true);
    }
}
