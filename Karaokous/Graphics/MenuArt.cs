using System.Security.Cryptography;
using SkiaSharp;

namespace Karaokous;

/// <summary>
/// Reuses packaged PNGs for common menu SVGs when the source and font selection still match.
/// </summary>
internal static class MenuArt
{
    public static readonly string[] Names = [
        "intro_bg.svg", "intro_sing.svg", "intro_configure.svg", "intro_quit.svg",
        "mainmenu_back_highlight.svg", "mainmenu_comment_bg.svg", "mainmenu_scomment_bg.svg", "logo.svg",
        "audiodevices_bg.svg", "audiodevices_dev_bg.svg", "device_selector.svg", "icon_pdev.svg"
    ];

    /// <summary>
    /// Derives the PNG filename from the SVG contents so a theme edit invalidates the cache.
    /// </summary>
    public static string CachedPath(string folder, string svg)
    {
        using var input = File.OpenRead(svg);
        return Path.Combine(folder, Convert.ToHexString(SHA256.HashData(input)) + ".png");
    }

    /// <summary>
    /// Uses a matching bundled bitmap when possible and renders custom SVGs with the active
    /// fonts.
    /// </summary>
    public static SKBitmap? Load(string path, ThemeFonts fonts)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "menu");
        string installed = Path.Combine(AppContext.BaseDirectory, "data", "themes") + Path.DirectorySeparatorChar;

        if (Names.Contains(Path.GetFileName(path)) && path.StartsWith(installed, StringComparison.Ordinal) &&
            !fonts.HasCustomFonts && Directory.Exists(folder))
        {
            string png = CachedPath(folder, path);

            if (File.Exists(png) && SKBitmap.Decode(png) is { } bitmap)
                return bitmap;
        }

        return SvgArt.Render(path, fonts);
    }
}
