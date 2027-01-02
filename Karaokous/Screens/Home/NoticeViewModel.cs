using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using QRCoder;
using QRCoder.Exceptions;
using static Karaokous.Canvas;

namespace Karaokous;

/// <summary>Formats the guest server notice and creates the code guests can scan.</summary>
/// <param name="Offset">Placement of the notice in the menu.</param>
/// <param name="TextWidth">Width allocated to the text.</param>
/// <param name="LineHeight">Height of each notice line.</param>
/// <param name="Link">Displayed address, shortened when necessary.</param>
/// <param name="Code">Scannable code, or null when unavailable.</param>
/// <param name="Backdrop">Contrast mask behind the text.</param>
internal sealed record NoticeViewModel(Thickness Offset, double TextWidth, double LineHeight, string Link,
    DrawingImage? Code, Bitmap Backdrop)
{
    public const string Heading = "Webserver active!";
    public const string Prompt = " connect to this computer";
    public const double NoticeHeight = .1 * Width;
    public static readonly Thickness ShadowMargin = new(-Shadow.SideInset, (NoticeHeight - Shadow.MaskHeight) / 2);

    /// <summary>
    /// Builds a notice for the active endpoint, omitting a QR code when a phone cannot use it.
    /// </summary>
    /// <param name="theme">Active menu artwork and text cache.</param>
    /// <param name="height">Available screen height in theme units.</param>
    /// <param name="address">Guest endpoint and scanning availability.</param>
    /// <returns>Measured notice with a display address and optional code.</returns>
    public static NoticeViewModel Create(MenuTheme theme, double height, GuestAddress address)
    {
        var code = address.CanScan ? Encode(address.Url) : null;
        const string face = "intro_webserver_notice";
        const double maxWidth = .34 * Width;
        var heading = theme.Label(face, Heading);
        double textHeight = (code == null ? .057 : .061) * Width;
        double maxScale = textHeight / (3 * heading.Height);

        // Prefer a complete path segment when the address still needs shortening.
        string full = "using: " + address.Text;
        string link = theme.TruncateLabel(face, full, maxWidth / (MenuTheme.MinLabelScale * maxScale));
        int slash = link.LastIndexOf('/');
        if (link != full && slash > link.IndexOf("://", StringComparison.Ordinal) + 2)
            link = link[..(slash + 1)] + "...";

        double widest = Math.Max(heading.Advance, Math.Max(theme.Label(face, Prompt).Advance, theme.Label(face, link).Advance));
        double scale = Math.Min(maxWidth / widest, maxScale);

        // Use the original 800 x 600 home layout for every theme. Keep the
        // QR code inside the right edge and clear of the footer.
        const double centerX = 578.12286 / 800;
        const double centerY = (432.7175 - 300) / 800;
        const double margin = .02 * Width;
        double half = widest * scale / 2;
        double right = Width - margin - (code == null ? 0 : .108 * Width);
        double x = Math.Clamp(centerX * Width, margin + half, right - half);
        double y = Math.Min(height / 2 + centerY * Width,
            height - .055 * Width - (code == null ? textHeight : NoticeHeight) / 2);

        return new NoticeViewModel(new Thickness(x - half, y - NoticeHeight / 2, 0, 0),
            2 * half, heading.Height * scale, link, code, theme.NoticeShadow(2 * half));
    }

    /// <summary>
    /// Encodes a guest URL with integer-sized modules, falling back to text for an oversized URL.
    /// </summary>
    static DrawingImage? Encode(string url)
    {
        try
        {
            using var code = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.M);

            // Keep one of QRCoder's four white modules as the quiet border.
            const int trim = 3;
            var modules = code.ModuleMatrix;
            int size = modules.Count - 2 * trim;

            // Bitmap filtering can be inherited from the scaled menu. Draw
            // solid runs of modules with aliased edges at the final resolution.
            var ink = new StreamGeometry();

            using (var path = ink.Open())
            {
                for (int y = 0; y < size; y++)
                {
                    var row = modules[y + trim];

                    for (int x = 0; x < size;)
                    {
                        if (!row[x + trim])
                        {
                            x++;
                            continue;
                        }

                        int left = x;

                        while (x < size && row[x + trim])
                            x++;

                        path.BeginFigure(new Point(left, y), true);
                        path.LineTo(new Point(x, y));
                        path.LineTo(new Point(x, y + 1));
                        path.LineTo(new Point(left, y + 1));
                        path.EndFigure(true);
                    }
                }
            }

            var drawing = new DrawingGroup();

            using (var context = drawing.Open())
            {
                context.FillRectangle(Brushes.White, new Rect(0, 0, size, size));
                context.DrawGeometry(Brushes.Black, null, ink);
            }

            return new DrawingImage(drawing);
        }
        catch (DataTooLongException)
        {
            return null;
        }
    }
}
