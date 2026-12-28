using System.Security.Cryptography;
using SkiaSharp;

namespace Karaokous;

internal static class MenuArt
{
    public static readonly string[] Names = [
        "intro_bg.svg", "intro_sing.svg", "intro_configure.svg", "intro_quit.svg",
        "mainmenu_back_highlight.svg", "mainmenu_comment_bg.svg", "mainmenu_scomment_bg.svg", "logo.svg",
        "audiodevices_bg.svg", "audiodevices_dev_bg.svg", "device_selector.svg", "icon_pdev.svg"
    ];

    // The resolved SVG is the source of truth. A theme override or an edit
    // changes the key, so a packaged PNG can never hide new artwork.
    public static string CachedPath(string folder, string svg)
    {
        using var input = File.OpenRead(svg);
        return Path.Combine(folder, Convert.ToHexString(SHA256.HashData(input)) + ".png");
    }

    public static SKBitmap? Load(string path, ThemeFonts fonts)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "menu");
        string installed = Path.Combine(AppContext.BaseDirectory, "data", "themes") + Path.DirectorySeparatorChar;
        if (Names.Contains(Path.GetFileName(path)) && path.StartsWith(installed, StringComparison.Ordinal) &&
            !fonts.HasCustomFonts && Directory.Exists(folder))
        {
            string png = CachedPath(folder, path);
            if (File.Exists(png) && SKBitmap.Decode(png) is { } bitmap) return bitmap;
        }
        return SvgArt.Render(path, fonts);
    }
}
