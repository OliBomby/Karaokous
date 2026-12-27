using Avalonia;
using Avalonia.Media.Imaging;
using QRCoder;
using QRCoder.Exceptions;
using SkiaSharp;
using static Karaokous.Canvas;

namespace Karaokous;

internal sealed record NoticeModel(Thickness Offset, double TextWidth, double LineHeight, string Link, Bitmap? Code)
{
    public const string Heading = "Webserver active!";
    public const string Prompt = " connect to this computer";

    public static NoticeModel Create(MenuTheme theme, double height, GuestAddress address, bool showCode)
    {
        var code = showCode && address.CanScan ? Encode(address.Url) : null;
        string label = address.Text.Length > 150 ? address.Text[..149] + "…" : address.Text;
        string link = "using: " + label;

        const string face = "intro_webserver_notice";
        var origin = theme.Style(face).Origin;
        var heading = theme.Label(face, Heading);
        double widest = Math.Max(heading.Advance, Math.Max(theme.Label(face, Prompt).Advance, theme.Label(face, link).Advance));
        double textHeight = (code == null ? .057 : .061) * Width;
        double scale = Math.Min(.34 * Width / widest, textHeight / (3 * heading.Height));

        // The theme specifies the center of the text. Leave room for the QR
        // code on the right, and for the hint along the bottom of the window.
        const double margin = .02 * Width;
        double half = widest * scale / 2;
        double right = Width - margin - (code == null ? 0 : .108 * Width);
        double x = Math.Clamp(Width / 2 + origin.X * Width, margin + half, right - half);
        double y = Math.Min(height / 2 + origin.Y * Width,
            height - .055 * Width - (code == null ? textHeight : .1 * Width) / 2);
        return new NoticeModel(new Thickness(x - half, y - .05 * Width, 0, 0),
            2 * half, heading.Height * scale, link, code);
    }

    static Bitmap? Encode(string url)
    {
        try
        {
            using var code = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.M);
            // Keep one of QRCoder's four white modules as the quiet border.
            const int trim = 3;
            var modules = code.ModuleMatrix;
            int size = modules.Count - 2 * trim;
            using var pixels = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Opaque);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    pixels.SetPixel(x, y, modules[y + trim][x + trim] ? SKColors.Black : SKColors.White);
            return MenuTheme.Copy(pixels);
        }
        catch (DataTooLongException) { return null; }
    }
}
