using static Karaoke.Canvas;

namespace Karaoke;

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
            case Screen.Browser: browser.Draw(canvas, stage, queue.Count); break;
            case Screen.Configure: DrawOptions(); break;
            case Screen.Folders: folders.Draw(canvas); break;
            case Screen.Queue: ShowQueue(); break;
            case Screen.Parts:
                MenuList.Draw(canvas, chosen!.Caption, ["All voices", .. chart!.Parts.Select(p => p.Name)], part,
                    "Select a vocal part, then press Enter");
                break;
            case Screen.Stage or Screen.Jukebox:
                stage?.Draw(showLyrics: pause == null);
                pause?.Draw(canvas);
                if (screen == Screen.Jukebox && stage?.Audio.Paused == true)
                    canvas.Text.Label("songs_song", "Paused", Width / 2, canvas.Height / 2, center: true);
                if (screen == Screen.Jukebox && Now - idle < 4)
                    canvas.Text.Label("songs_song", browser.Selected?.Caption ?? "", 42, canvas.Height - 75);
                break;
        }

        if (screen is not (Screen.Stage or Screen.Jukebox))
        {
            var logo = canvas.Image("logo.svg");
            if (logo != null) canvas.Draw(logo, 68.3, 13.66, logo.Aspect * 136.6, 136.6);
        }
        if (expires > Now)
        {
            canvas.Box(193, 72, 980, 80, 195);
            canvas.Text.Label("mainmenu_option_selected", notice, 683, 112, 920, .84, center: true);
        }
    }

    void ShowQueue()
    {
        var entries = queue.Snapshot();
        var rows = entries.Select(e =>
        {
            var user = e.Entry.Name == null ? "" : $"[{e.Entry.Name}] ";
            var seconds = (int)e.StartsIn;
            return $"{(e.Confirmed ? "" : "~")}{seconds / 60:00}:{seconds % 60:00}   {user}{e.Entry.Song.Caption}";
        }).ToArray();
        int remaining = Math.Max(0, settings.Timeout - (int)(Now - idle));
        var title = remaining > 0 && rows.Length > 0 ? $"Playlist    ·    Next song in {remaining}s" : "Playlist";
        MenuList.Draw(canvas, title, rows.Length == 0 ? ["No songs queued"] : rows, queueIndex,
            "Enter play     Ctrl+↑↓ move     Ctrl+S shuffle     Delete remove     Esc browse");
    }
}
