using QRCoder;
using QRCoder.Exceptions;
using static Karaokous.Canvas;

namespace Karaokous;

internal sealed class WebserverNotice : IDisposable
{
    QRCodeData? code;
    string? encodedUrl;

    public void Draw(Canvas canvas, GuestAddress? address, bool showCode)
    {
        if (address == null) return;
        var qr = showCode && address.CanScan ? Code(address.Url) : null;

        var text = canvas.Text;
        var style = text.StyleFor("intro_webserver_notice");
        var heading = text.Raster("Webserver active!", style, false);
        var prompt = text.Raster(" connect to this computer", style, false);
        string label = address.Text.Length > 150 ? address.Text[..149] + "…" : address.Text;
        var link = text.Raster("using: " + label, style, false);

        // Reserve the bottom strip for the menu hint. The code sits next to
        // the widest line, so a custom event URL can move the group left.
        const double size = .10 * Width;
        const double gap = .008 * Width;
        const double margin = .02 * Width;
        double maxWidth = Math.Max(heading.Advance, Math.Max(prompt.Advance, link.Advance));
        double height = qr == null ? .057 * Width : .061 * Width;
        double scale = Math.Min(.34 * Width / maxWidth, height / (3 * heading.Height));
        double half = maxWidth * scale / 2;
        double right = Width - margin - (qr == null ? 0 : size + gap);
        double x = Math.Clamp(Width / 2 + style.Origin.X * Width, margin + half, right - half);
        double y = canvas.Height / 2 + style.Origin.Y * Width;
        y = Math.Min(y, canvas.Height - .055 * Width - (qr == null ? height : size) / 2);

        text.Draw(heading, x, y - heading.Height * scale, scale);
        text.Draw(prompt, x, y, scale);
        text.Draw(link, x, y + heading.Height * scale, scale);
        if (qr != null) DrawCode(canvas, qr, x + half + gap, y - size / 2, size);
    }

    QRCodeData? Code(string url)
    {
        if (url == encodedUrl) return code;
        code?.Dispose();
        encodedUrl = url;
        try { code = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.M); }
        catch (DataTooLongException) { code = null; }
        return code;
    }

    static void DrawCode(Canvas canvas, QRCodeData qr, double left, double top, double size)
    {
        // QRCoder supplies four white modules per side. The original theme
        // uses one. Round shared edges to whole pixels at any window scale.
        const int trim = 3;
        var modules = qr.ModuleMatrix;
        int count = modules.Count - 2 * trim;
        double Edge(int i) => Math.Round(i * size * canvas.Scale / count) / canvas.Scale;
        left = Math.Round(left * canvas.Scale) / canvas.Scale;
        top = Math.Round(top * canvas.Scale) / canvas.Scale;
        canvas.Box(left, top, Edge(count), Edge(count), 255, 255);
        for (int row = 0; row < count; row++)
        {
            for (int column = 0; column < count; column++)
            {
                if (!modules[row + trim][column + trim]) continue;
                double x = Edge(column), y = Edge(row);
                canvas.Box(left + x, top + y, Edge(column + 1) - x, Edge(row + 1) - y, 255);
            }
        }
    }

    public void Dispose() => code?.Dispose();
}
