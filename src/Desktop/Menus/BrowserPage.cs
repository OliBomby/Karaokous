using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Windows.Input;

namespace Karaokous;

internal sealed class BrowserPage : MenuPage
{
    public ImageBrush? Artwork { get; }
    public SongBrowser Picker { get; }
    public Bitmap? Ground { get; }
    public Bitmap? Mask { get; }
    public CroppedBitmap? Icon { get; }
    public bool Multiple { get; }
    public string Title { get; }
    public string Caption { get; }
    public Cover[] Songs { get; }
    public Cover[] Requests { get; }
    public ICommand CaptionCommand { get; }

    public BrowserPage(BrowserScreen screen, MenuActions actions, MenuTheme theme, double height,
        Playlist queue, Action chooseSong)
    {
        var song = screen.Selected;
        var picker = screen.Picker;
        Picker = picker;
        if (!screen.ShowVideo)
        {
            if (song?.Background is { } path && theme.Picture(path) is { } image)
            {
                bool tile = image.PixelSize.Width <= 512 || image.Size.Width <= image.Size.Height * 1.1;
                Artwork = new ImageBrush(image)
                {
                    Stretch = tile ? Stretch.Fill : Stretch.UniformToFill,
                    TileMode = tile ? TileMode.Tile : TileMode.None
                };
            }
            else Background = theme.Picture("songs_bg_default.svg");
        }
        Ground = theme.Picture("songs_bg_ground.svg");
        Mask = theme.Picture("songs_bg.svg");
        Title = picker.Title(song);
        Caption = picker.Caption(song, queue.Count);

        // The first of the eight instrument sprites is the vocalist.
        if (song?.Voices > 0 && theme.Picture("instruments.svg") is { } strip)
            Icon = new CroppedBitmap(strip, new PixelRect(0, 0, strip.PixelSize.Width / 8, strip.PixelSize.Height));
        Multiple = song?.Voices > 1;

        var playlist = actions.Run(screen.OpenPlaylist);
        CaptionCommand = picker.Focus == SongBrowser.Row.Playlist ? playlist : actions.Run(screen.AdvanceCaption);

        Songs = Cover.Carousel(theme, height, picker, i => i == picker.Index
            ? actions.Run(chooseSong)
            : actions.Run(() => screen.Select(i)));
        Requests = Cover.Requests(theme, height, queue.Snapshot(9), stacked: true, _ => playlist);
    }
}
