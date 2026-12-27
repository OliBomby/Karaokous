using QRCoder;
using static Karaoke.Canvas;

namespace Karaoke;

internal sealed partial class Desktop
{
    QRCodeData? code;
    string? encodedUrl;

    void Paint()
    {
        switch (screen)
        {
            case Screen.Home: MainMenu(); break;
            case Screen.Browser: SongPicker(); break;
            case Screen.Configure:
                List("Configure", Options().Select(o => $"{o.Label}    ‹ {o.Value} ›").ToArray(), option,
                    "← → change     Ctrl+S save     Esc back");
                break;
            case Screen.Folders: ShowFolders(); break;
            case Screen.Queue: ShowQueue(); break;
            case Screen.Parts:
                List(chosen!.Caption, ["All voices", .. chart!.Parts.Select(p => p.Name)], part,
                    "Select a vocal part, then press Enter");
                break;
            case Screen.Stage or Screen.Jukebox:
                stage?.Draw();
                if (pauseIndex >= 0) PauseMenu();
                else if (stage?.Audio.Paused == true) canvas.Draw(canvas.Image("sing_pause.svg"), 640, canvas.Height / 2 - 43, 86, 86);
                if (screen == Screen.Jukebox && Now - idle < 4)
                    canvas.Text.Label("songs_song", Selected?.Caption ?? "", 42, canvas.Height - 75);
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

    void Footer(string message)
    {
        canvas.Draw(canvas.Image("mainmenu_comment_bg.svg"), 0, canvas.Height - 62, Width, 48);
        canvas.Text.Label("mainmenu_comment", message, 27, canvas.Height - 38);
    }

    void MainMenu()
    {
        canvas.Background(canvas.Image("intro_bg.svg"));
        string picture = home switch { 2 => "intro_configure", 3 => "intro_quit", _ => "intro_sing" };
        canvas.Background(canvas.Image(picture + ".svg"));
        var labels = new[] { "Start performing!", "View playlist", "Configure", "Quit" };
        for (int i = 0; i < HomeItems.Length; i++)
        {
            double y = canvas.Height / 2 + (i - 1.55) * Math.Min(89, canvas.Height / 8);
            if (i == home) canvas.Draw(canvas.Image("mainmenu_back_highlight.svg"), 164, y - 25, 306, 51);
            canvas.Text.Label(i == home ? "mainmenu_option_selected" : "mainmenu_option", HomeItems[i], 205, y);
        }
        Footer(loaded ? labels[home] : "Scanning songs…");
        if (address != null && (settings.Lan || settings.Url.Length > 0)) ShowCode(address);
    }

    void ShowCode(string url)
    {
        if (url != encodedUrl)
        {
            code?.Dispose();
            code = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.M);
            encodedUrl = url;
        }
        var modules = code!.ModuleMatrix;
        double scale = Math.Max(1, Math.Floor(180 / modules.Count * canvas.Scale)) / canvas.Scale;
        double size = modules.Count * scale;
        canvas.Box(Width - size - 26, 20, size, size, 255, 255);
        for (int y = 0; y < modules.Count; y++)
            for (int x = 0; x < modules.Count; x++)
                if (modules[y][x]) canvas.Box(Width - size - 26 + x * scale, 20 + y * scale, scale, scale, 255);
        canvas.Text.Label("songs_order", url, Width - 116, size + 42, 212, center: true);
    }

    void List(string title, string[] items, int selection, string footer)
    {
        canvas.Background(canvas.Image("intro_bg.svg"));
        canvas.Box(92, 161, 1182, canvas.Height - 246, 165);
        canvas.Text.Label("mainmenu_option_selected", title, 137, 200, 1050);
        int count = Math.Max(1, (int)((canvas.Height - 326) / 53));
        int start = Math.Clamp(selection - count / 2, 0, Math.Max(0, items.Length - count));
        for (int i = start; i < Math.Min(items.Length, start + count); i++)
        {
            double y = 265 + (i - start) * 53;
            if (i == selection) canvas.Draw(canvas.Image("mainmenu_back_highlight.svg"), 112, y - 26, 1100, 52);
            canvas.Text.Label("mainmenu_option_selected", items[i], 139, y, 1080, .8, i == selection ? 1 : .68);
        }
        Footer(footer);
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
        List(title, rows.Length == 0 ? ["No songs queued"] : rows, queueIndex,
            "Enter play     Ctrl+↑↓ move     Ctrl+S shuffle     Delete remove     Esc browse");
    }

    void PauseMenu()
    {
        canvas.Box(0, 0, Width, canvas.Height, 110);
        for (int i = 0; i < PauseItems.Length; i++)
        {
            double y = canvas.Height / 2 + (i - 1.5) * 76;
            if (i == pauseIndex) canvas.Draw(canvas.Image("mainmenu_back_highlight.svg"), 443, y - 34, 480, 68);
            canvas.Text.Label("sing_popup_text", PauseItems[i], 683, y, 450, .6, i == pauseIndex ? 1 : .6, true);
        }
    }

    void SongPicker()
    {
        var song = Selected;
        if (stage != null && stage.Song == song) stage.Draw();
        else canvas.Background(canvas.Image(song?.Background ?? "songs_bg_default.svg"));
        canvas.Background(canvas.Image("songs_bg_ground.svg"));
        canvas.Background(canvas.Image("songs_bg.svg"));
        string label = song == null ? (catalog.Songs.Length == 0 ? "Drop your song folder here" : "No matching songs")
            : $"{song.Artist}: {song.Title}" + (settings.Favorites.Contains(song.File) ? " ★" : "");
        canvas.Text.Label("songs_song", label, 44, canvas.Height / 2 + 71, 1250);
        if (song != null)
        {
            for (int i = Math.Max(0, selected - 2); i < Math.Min(visible.Length, selected + 5); i++)
            {
                var item = visible[i];
                var cover = canvas.Image(item.Cover ?? item.Background ?? "no_cover.svg");
                if (cover == null) continue;
                double w = (i == selected ? 198 : 172) * Math.Min(1, cover.Aspect);
                double h = w / cover.Aspect;
                var x = 562 + (i - selected) * 204 - w / 2;
                canvas.Draw(cover, x, canvas.Height - 47 - h, w, h, i == selected ? 1 : .72);
                canvas.Draw(cover, x, canvas.Height - 47, w, h, .32);
            }
            canvas.VoiceIcons(song.Voices);
        }
        string caption = row switch
        {
            0 => $"Playlist ({queue.Count})   ↵ open",
            2 => $"←  Sort by {orders[order]}  →",
            3 => $"←  {filters[filter]}  →",
            4 => $"{song?.Genre}   {song?.Year}   {song?.Language}   {song?.Creator}",
            _ => $"{(search == "" ? "<type to search>" : search)}  ↔ songs   ↕ options"
        };
        canvas.Text.Label("songs_order", caption, 718, canvas.Height - 42, 1180, center: true);
    }
}
