using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Windows.Input;

namespace Karaokous;

internal static class BrowserArtwork
{
    // BrowserAnimation scrolls repeating tiles and slowly zooms full-size images.
    public static ImageBrush? Background(MenuTheme theme, Song? song)
    {
        if (theme.Picture(song?.Background) is not { } image) return null;

        bool tile = image.PixelSize.Width <= 512 || image.Size.Width <= image.Size.Height * 1.1;
        var brush = new ImageBrush(image)
        {
            Stretch = tile ? Stretch.Fill : Stretch.UniformToFill,
            TileMode = tile ? TileMode.Tile : TileMode.None
        };
        BrowserAnimation.MoveBackground(brush, 0);
        return brush;
    }

    public static CroppedBitmap? VocalIcon(MenuTheme theme, Song? song)
    {
        // The first of the eight instrument sprites is the vocalist.
        if (song?.Voices > 0 && theme.Picture("instruments.svg") is { } strip)
            return new CroppedBitmap(strip, new PixelRect(0, 0, strip.PixelSize.Width / 8, strip.PixelSize.Height));
        return null;
    }

    public static Cover[] Carousel(MenuTheme theme, double height, SongBrowser picker, Func<int, ICommand> choose)
    {
        List<Cover> covers = [];
        int first = Math.Max(0, picker.Index - 2);
        int last = Math.Min(picker.Count - 1, picker.Index + 5);
        for (int i = first; i <= last; i++)
        {
            var song = picker.Visible[i];
            if (Cover.Artwork(theme, song) is not { } image) continue;
            double aspect = image.Size.Width / image.Size.Height;
            double w = .17 * Canvas.Width * Math.Min(1, aspect);
            var cover = new Cover(image, song.Caption, choose(i), w, w / aspect, i, reflect: true);
            cover.Place(picker.Index, height, picker.Focus == SongBrowser.Row.Songs && i == picker.Index);
            covers.Add(cover);
        }
        return covers.ToArray();
    }
}
