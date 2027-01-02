using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using static Karaokous.Canvas;

namespace Karaokous;

/// <summary>
/// Positions a selectable cover and its optional reflection in the carousel or playlist.
/// </summary>
/// <param name="image">Artwork displayed on the cover.</param>
/// <param name="name">Accessible label for the song.</param>
/// <param name="command">Command invoked when selected.</param>
/// <param name="width">Unprojected image width.</param>
/// <param name="height">Unprojected image height.</param>
/// <param name="index">Position in the song or request list.</param>
/// <param name="carouselLength">Song count for carousel projection, zero for a flat playlist cover.</param>
internal sealed class Cover(Bitmap image, string name, ICommand command, double width, double height,
    int index, int carouselLength = 0) : ObservableObject
{
    const double Camera = 1.5;
    const double Slot = .2;
    const double FarDepth = -.5;

    public Bitmap Image { get; } = image;
    public string Name { get; } = name;
    public ICommand Command { get; } = command;
    public double ImageWidth { get; } = width;
    public double ImageHeight { get; } = height;
    public int Index { get; } = index;
    public bool Reflect => Projection != null;
    public MatrixTransform? Projection { get; } = carouselLength > 0 ? new MatrixTransform() : null;
    public double Opacity { get; private set => SetProperty(ref field, value); } = 1;
    public Thickness Offset { get; private set => SetProperty(ref field, value); }
    public double Pulse { get; set => SetProperty(ref field, value); }

    /// <summary>Dimming applied as a cover moves away from the focused selection.</summary>
    public double Shade
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
                OnPropertyChanged(nameof(ReflectionShade));
        }
    }

    /// <summary>Dimming for the reflected copy, including the theme's reduction in brightness.</summary>
    public double ReflectionShade => 1 - (1 - Shade) * Math.Sqrt(.4);

    /// <summary>Resolves cover art with a themed placeholder when a song has no usable image.</summary>
    /// <param name="theme">Active menu artwork and text cache.</param>
    /// <param name="song">Selected song and its media paths.</param>
    /// <returns>Image and aspect ratio, or null if even the placeholder is unavailable.</returns>
    public static (Bitmap Image, double Aspect)? Artwork(MenuTheme theme, Song song)
    {
        if (theme.Songs.GetCover(song) is { } picture)
            return (picture.Cover, picture.Aspect);

        var fallback = theme.Picture("no_cover.svg");

        return fallback == null ? null : (fallback, fallback.Size.Width / fallback.Size.Height);
    }

    /// <summary>
    /// Builds clickable covers for the visible part of the queue, preserving request identity.
    /// </summary>
    /// <param name="theme">Source of cover artwork and placeholders.</param>
    /// <param name="height">Viewport height in theme units.</param>
    /// <param name="rows">Upcoming requests in playback order.</param>
    /// <param name="stacked">Whether to project the covers in a stack for the browser.</param>
    /// <param name="choose">Creates a command for a particular request, independent of its row number.</param>
    public static Cover[] Requests(MenuTheme theme, double height, Upcoming[] rows,
        bool stacked, Func<Request, ICommand> choose)
    {
        List<Cover> covers = [];

        for (int i = Math.Min(9, rows.Length) - 1; i >= 0; i--)
        {
            var entry = rows[i].Entry;

            if (Artwork(theme, entry.Song) is not (var image, var aspect))
                continue;

            double scale = 1;
            double center = (.1 + .1 * i) * Width;
            double bottom = height - .015 * Width;

            if (stacked)
            {
                double position = i / (double)Math.Max(5, rows.Length);
                scale = Camera / (1.2 + .2 * position);
                center = Width * (.5 + (-.35 + .06 * position) * scale);
                bottom = Math.Min(height - 5, height / 2 + (height / 2 - .06 * Width) * scale);
            }

            double w = .08 * Width * scale * Math.Min(1, aspect);
            double h = w / aspect;

            covers.Add(new Cover(image, entry.Song.Caption, choose(entry), w, h, i)
            {
                Offset = new Thickness(center - w / 2, bottom - h, 0, 0)
            });
        }

        return covers.ToArray();
    }

    /// <summary>Allow one extra slot beyond each edge for scrolling at the farthest depth.</summary>
    public static int SlotsPerSide(double width)
    {
        double scale = Camera / (Camera - FarDepth);
        return (int)Math.Ceiling(width / (2 * Slot * Width * scale)) + 1;
    }

    /// <summary>Projects this cover relative to the animated cursor and updates its reflection.</summary>
    /// <param name="cursor">Fractional center position in the song list.</param>
    /// <param name="size">Carousel dimensions in theme units.</param>
    /// <param name="focused">Whether the song row currently has keyboard focus.</param>
    public void Place(double cursor, Size size, bool focused)
    {
        // Keep a pair side by side and move the highlight. Wrapping two covers
        // would swap them under the pointer and always select the left slot.
        double center = carouselLength % 2 == 0 ? .5 : 0;
        double offset = carouselLength == 2 ? Index - center :
            Math.IEEERemainder(Index - cursor - center, carouselLength);

        // Fade the outer cover as it crosses to the other side.
        Opacity = Math.Min(1, carouselLength - 2 * Math.Abs(offset));
        double position = offset + center + .5;
        double light = carouselLength == 2 ? .4 : .4 + .6 * Highlight(position);
        Shade = focused ? 0 : 1 - Math.Sqrt(light);

        double scale = Camera / (Camera - Depth(position));
        double x = Slot * (position - 1) * Width;
        double y = size.Height / 2;
        Offset = new Thickness(size.Width / 2 + x * scale - ImageWidth / 2, y + y * scale - ImageHeight, 0, 0);

        // Project about the center of the bottom edge. The denominator
        // changes across a tilted cover, giving each edge its own depth.
        double angle = -Math.Atan2(Depth(position + .5) - Depth(position - .5), Slot);
        double slope = Math.Sin(angle) / (Width * (Camera - Depth(position)));
        Projection!.Matrix = new Matrix(
            scale * (Math.Cos(angle) - x * slope), -scale * y * slope, slope,
            0, scale, 0,
            0, 0, 1);
    }

    static double Depth(double position) => FarDepth + .3 * Highlight(position);

    /// <summary>Calculates the emphasis of a cover as it approaches the center of the carousel.</summary>
    static double Highlight(double position)
    {
        double t = Math.Clamp(1 - Math.Abs(position) / 3.5, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
