using static Karaokous.Canvas;

namespace Karaokous;

internal sealed partial class Desktop
{
    void Paint()
    {
        switch (screen)
        {
            case Screen.Home:
                string? guestUrl = settings.Lan || settings.Url.Length > 0 ? address : null;
                home.Draw(canvas, loaded, guestUrl);
                break;
            case Screen.Configure: configuration.Draw(canvas, Now); break;
            case Screen.Devices: devices.Draw(canvas); break;
            case Screen.Folders: folders.Draw(canvas); break;
            case Screen.Browser: browser.Draw(canvas, stage, queue.Count); break;
            case Screen.Queue:
                int remaining = Math.Max(0, settings.Timeout - (int)(Now - idle));
                playlistMenu.Draw(canvas, remaining);
                break;
            case Screen.Parts: selection!.Draw(canvas); break;
            case Screen.Stage or Screen.Jukebox:
                stage?.Draw(showLyrics: pause == null);
                pause?.Draw(canvas);
                if (screen == Screen.Jukebox) DrawJukeboxCaption();
                break;
        }

        if (screen is not (Screen.Stage or Screen.Jukebox)) DrawLogo();
        if (expires > Now)
        {
            canvas.Box(193, 72, 980, 80, 195);
            canvas.Text.Label("mainmenu_option_selected", notice, 683, 112, 920, .84, center: true);
        }
    }

    void DrawJukeboxCaption()
    {
        if (stage?.Audio.Paused == true)
            canvas.Text.Label("songs_song", "Paused", Width / 2, canvas.Height / 2, center: true);
        if (Now - idle < 4)
            canvas.Text.Label("songs_song", browser.Selected?.Caption ?? "", 42, canvas.Height - 75);
    }

    void DrawLogo()
    {
        const double height = 136.6;
        var logo = canvas.Image("logo.svg");
        if (logo != null) canvas.Draw(logo, 68.3, 13.66, logo.Aspect * height, height);
    }
}
