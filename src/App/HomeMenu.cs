using QRCoder;
using static Karaokous.Canvas;

namespace Karaokous;

internal sealed class HomeMenu(Action perform, Action playlist, Action configure, Action quit) : IDisposable
{
    record Item(string Label, string Hint, string Artwork, Action Activate);

    readonly Item[] items =
    [
        new("Perform",   "Start performing!",                "intro_sing.svg",      perform),
        new("Playlist",  "View playlist",                    "intro_sing.svg",      playlist),
        new("Configure", "Configure audio and game options.", "intro_configure.svg", configure),
        new("Quit",      "Quit",                             "intro_quit.svg",      quit)
    ];

    int selected;
    QRCodeData? code;
    string? encodedUrl;

    public void HandleKey(SDL_Keycode key)
    {
        switch (key)
        {
            case SDLK_UP: selected = (selected + items.Length - 1) % items.Length; break;
            case SDLK_DOWN: selected = (selected + 1) % items.Length; break;
            case SDLK_RETURN: items[selected].Activate(); break;
            case SDLK_ESCAPE: quit(); break;
        }
    }

    public void Draw(Canvas canvas, bool loaded, string? guestUrl)
    {
        var current = items[selected];
        canvas.DrawMenuBackground((long)SDL_GetTicks64());
        canvas.Background(canvas.Image(current.Artwork));

        // Keep the theme's vertical offset and tighten the rows on short windows.
        double spacing = Math.Min(89, canvas.Height / 8);
        for (int i = 0; i < items.Length; i++)
        {
            double y = canvas.Height / 2 + (i - 1.55) * spacing;
            bool highlighted = i == selected;
            if (highlighted)
                canvas.Draw(canvas.Image("mainmenu_back_highlight.svg"), 164, y - 25, 306, 51);

            string style = highlighted ? "mainmenu_option_selected" : "mainmenu_option";
            canvas.Text.Label(style, items[i].Label, 205, y);
        }

        MenuList.DrawFooter(canvas, loaded ? current.Hint : "Scanning songs…");
        if (guestUrl != null) DrawGuestCode(canvas, guestUrl);
    }

    void DrawGuestCode(Canvas canvas, string url)
    {
        if (code == null || url != encodedUrl)
        {
            code?.Dispose();
            code = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.M);
            encodedUrl = url;
        }

        // Each square needs an integer number of display pixels to stay sharp.
        var modules = code.ModuleMatrix;
        double pixels = Math.Max(1, Math.Floor(180 / modules.Count * canvas.Scale));
        double size = modules.Count * pixels / canvas.Scale;
        double left = Width - size - 26;
        canvas.Box(left, 20, size, size, 255, 255);

        for (int row = 0; row < modules.Count; row++)
        {
            for (int column = 0; column < modules.Count; column++)
            {
                if (!modules[row][column]) continue;
                double x = left + column * pixels / canvas.Scale;
                double y = 20 + row * pixels / canvas.Scale;
                canvas.Box(x, y, pixels / canvas.Scale, pixels / canvas.Scale, 255);
            }
        }

        canvas.Text.Label("songs_order", url, Width - 116, size + 42, 212, center: true);
    }

    public void Dispose() => code?.Dispose();
}
