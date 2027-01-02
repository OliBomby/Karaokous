using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Windows.Input;

namespace Karaokous;

/// <summary>Selects themed browser images and creates the visible set of interactive covers.</summary>
internal static class BrowserArtwork
{
    /// <summary>Falls back to the cover for songs without a separate backdrop.</summary>
    /// <param name="theme">Active menu artwork and text cache.</param>
    /// <param name="song">Current song or null for an empty selection.</param>
    /// <param name="picture">Receives the cached artwork, or null if none is available yet.</param>
    /// <returns>False only while a requested image is still loading.</returns>
    public static bool TryBackground(MenuTheme theme, Song? song, out SongPictures.Picture? picture) =>
        theme.Songs.TryBackground(song, out picture);

    /// <summary>Retains the zoom position when neighboring covers finish loading.</summary>
    public static ImageBrush? Photo(Bitmap? image, ImageBrush? current)
    {
        if (image == null)
            return null;

        if (current?.Source == image)
            return current;

        var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        BrowserAnimation.ZoomBackground(brush, 0);

        return brush;
    }

    /// <summary>Draws one overlapping singer per vocal part, from right to left.</summary>
    public static DrawingImage? VocalIcon(MenuTheme theme, Song? song)
    {
        if (song is not { Voices: > 0 } || theme.Picture("instruments.svg") is not { } strip)
            return null;

        // The first of the eight instrument sprites is the vocalist.
        var singer = new CroppedBitmap(strip, new PixelRect(0, 0, strip.PixelSize.Width / 8, strip.PixelSize.Height));
        var row = new DrawingGroup();

        for (int i = song.Voices - 1; i >= 0; i--)
            row.Children.Add(new ImageDrawing { ImageSource = singer, Rect = new Rect(i * 37, 0, 123, 123) });

        return new DrawingImage(row);
    }

    /// <summary>
    /// Fit the theme's 1366 × 768 layout to the shorter dimension. On wide screens
    /// the row gains horizontal space while retaining the gap below the title.
    /// </summary>
    public static Size CarouselSize(double height)
    {
        double scale = Math.Min(1, height / 768);
        return new Size(Canvas.Width / scale, height / scale);
    }

    /// <summary>Builds the visible covers and binds them to the corresponding library positions.</summary>
    /// <param name="theme">Active menu artwork and text cache.</param>
    /// <param name="size">Dimensions of the scaled carousel.</param>
    /// <param name="picker">Browser selection and visible song list.</param>
    /// <param name="choose">Creates a command for a song index.</param>
    /// <returns>Selectable covers in display order including neighboring slots.</returns>
    public static Cover[] Carousel(MenuTheme theme, Size size, SongBrowser picker, Func<int, ICommand> choose)
    {
        List<Cover> covers = [];
        // Keep the trailing edge covered while the row catches up at full repeat speed.
        int side = Cover.SlotsPerSide(size.Width) + 3;
        int count = Math.Min(picker.Count, 2 * side);
        int first = count == 2 ? 0 : picker.Index - (count - 1) / 2;

        for (int i = first; i < first + count; i++)
        {
            int index = picker.Wrap(i);
            var song = picker.Visible[index];

            if (Cover.Artwork(theme, song) is not (var image, var aspect))
                continue;

            double w = .17 * Canvas.Width * Math.Min(1, aspect);
            var cover = new Cover(image, song.Caption, choose(i), w, w / aspect, index, picker.Count);

            cover.Place(picker.Slot, size, picker.Focus == SongBrowser.Row.Songs && index == picker.Index);
            covers.Add(cover);
        }

        return covers.ToArray();
    }
}
