namespace Karaokous;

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

    public static string? PlaylistBackground(string theme)
    {
        foreach (string folder in Folders(theme))
        {
            string path = Path.Combine(folder, "backgrounds");
            if (!Directory.Exists(path)) continue;

            var files = Directory.GetFiles(path).Where(file => Path.GetExtension(file).ToLowerInvariant()
                is ".jpg" or ".jpeg" or ".png" or ".svg" or ".webp").ToArray();
            if (files.Length > 0) return files[Random.Shared.Next(files.Length)];
        }
        return "songs_bg_default.svg";
    }

    public static IEnumerable<string> Files(string theme, string folder) =>
        Folders(theme).Select(d => Path.Combine(d, folder)).Where(Directory.Exists)
            .SelectMany(d => Directory.GetFiles(d)).Distinct();
}
