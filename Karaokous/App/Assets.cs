namespace Karaokous;

/// <summary>
/// Resolves individual theme assets so a user can override one file and inherit the rest.
/// </summary>
internal static class Assets
{
    static readonly string Root = Environment.GetEnvironmentVariable("KARAOKOUS_DATA") ??
        Path.Combine(AppContext.BaseDirectory, "data");

    /// <summary>
    /// Enumerates search roots in precedence order, ending with the default theme and shared
    /// data.
    /// </summary>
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

    /// <summary>Lists distinct installed and user theme names for the theme picker.</summary>
    public static string[] Themes() => new[] { Storage.Home, Root }
        .Select(p => Path.Combine(p, "themes")).Where(Directory.Exists)
        .SelectMany(p => Directory.GetDirectories(p)).Select(p => Path.GetFileName(p))
        .Distinct().Order().ToArray();

    /// <summary>
    /// Returns the first existing path in the theme search order, or null for a missing asset.
    /// </summary>
    /// <param name="theme">Name of the active theme.</param>
    /// <param name="name">Relative asset path within the theme.</param>
    /// <returns>The resolved file path, or null if every fallback is missing.</returns>
    public static string? Find(string theme, string name) =>
        Folders(theme).Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);

    /// <summary>
    /// Picks from the first theme folder with usable pictures, falling back to the built-in SVG.
    /// </summary>
    public static string? RandomBackground(string theme)
    {
        foreach (string folder in Folders(theme))
        {
            string path = Path.Combine(folder, "backgrounds");

            if (!Directory.Exists(path))
                continue;

            var files = Directory.GetFiles(path).Where(file => Path.GetExtension(file).ToLowerInvariant()
                is ".jpg" or ".jpeg" or ".png" or ".svg" or ".webp").ToArray();

            if (files.Length > 0)
                return files[Random.Shared.Next(files.Length)];
        }

        return "songs_bg_default.svg";
    }

    /// <summary>Lists unique files in matching subfolders across the theme search path.</summary>
    public static IEnumerable<string> Files(string theme, string folder) =>
        Folders(theme).Select(d => Path.Combine(d, folder)).Where(Directory.Exists)
            .SelectMany(d => Directory.GetFiles(d)).Distinct();
}
