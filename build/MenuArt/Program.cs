using Karaokous;
using SkiaSharp;

if (args is ["--wordmarks", var root, var georgia, var arciform])
{
    Wordmarks.Generate(root, georgia, arciform);
    return;
}

// Render with the host's Skia build, even when packaging for another OS.
// Always use the repository's fonts and artwork, never the operator's profile.
if (args is not [var data, var destination])
    throw new ArgumentException("Expected the data directory and output directory");

Environment.SetEnvironmentVariable("KARAOKOUS_DATA", Path.GetFullPath(data));
Storage.Home = Path.GetFullPath(data);
Directory.CreateDirectory(destination);

foreach (var theme in Assets.Themes())
{
    using var fonts = new ThemeFonts(theme);

    foreach (var name in MenuArt.Names)
    {
        string svg = Path.Combine(data, "themes", theme, name);

        if (!File.Exists(svg))
            continue;

        string png = MenuArt.CachedPath(destination, svg);

        if (File.Exists(png))
            continue;

        using var image = SvgArt.Render(svg, fonts) ?? throw new InvalidDataException(svg);
        using var output = File.Create(png);

        if (!image.Encode(output, SKEncodedImageFormat.Png, 100))
            throw new IOException(png);
    }
}
