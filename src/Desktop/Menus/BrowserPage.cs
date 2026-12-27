using Avalonia;
using Avalonia.Media.Imaging;
using System.Windows.Input;

namespace Karaokous;

internal sealed class BrowserPage
{
    public Bitmap? Background { get; }
    public Bitmap? Ground { get; }
    public Bitmap? Mask { get; }
    public CroppedBitmap? Icon { get; }
    public bool Multiple { get; }
    public string Title { get; }
    public string Caption { get; }
    public Cover[] Songs { get; }
    public Cover[] Requests { get; }
    public ICommand CaptionCommand { get; }

    public BrowserPage(BrowserScreen screen, MenuActions actions, MenuTheme theme, double height, Playlist queue)
    {
        var song = screen.Selected;
        var picker = screen.Picker;
        if (!screen.ShowVideo) Background = theme.Picture(song?.Background ?? "songs_bg_default.svg");
        Ground = theme.Picture("songs_bg_ground.svg");
        Mask = theme.Picture("songs_bg.svg");
        Title = picker.Title(song);
        Caption = picker.Caption(song, queue.Count);

        // The first of the eight instrument sprites is the vocalist.
        if (song?.Voices > 0 && theme.Picture("instruments.svg") is { } strip)
            Icon = new CroppedBitmap(strip, new PixelRect(0, 0, strip.PixelSize.Width / 8, strip.PixelSize.Height));
        Multiple = song?.Voices > 1;

        var playlist = actions.Activate(picker.FocusPlaylist);
        CaptionCommand = picker.Focus switch
        {
            SongBrowser.Row.Playlist => playlist,
            SongBrowser.Row.Sort or SongBrowser.Row.Filter => actions.Activate(key: Key.Right),
            _ => actions.Activate(key: Key.Down)
        };

        Songs = Cover.Carousel(theme, height, picker, i => i == picker.Index
            ? actions.Activate(picker.FocusSongs)
            : actions.Run(() => screen.Select(i)));
        Requests = Cover.Requests(theme, height, queue.Snapshot(9), stacked: true, _ => playlist);
    }
}
