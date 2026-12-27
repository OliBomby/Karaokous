using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using static Karaokous.Canvas;

namespace Karaokous;

// One cover is a clickable image. The song browser mirrors it below the
// baseline. Both halves share the same perspective transform.
internal sealed class Cover(Bitmap image, string name, ICommand command, double width, double height,
    int index, bool reflect = false) : ObservableObject
{
    const double Camera = 1.5;
    const double Slot = .2;

    public Bitmap Image { get; } = image;
    public string Name { get; } = name;
    public ICommand Command { get; } = command;
    public double ImageWidth { get; } = width;
    public double ImageHeight { get; } = height;
    public int Index { get; } = index;
    public bool Reflect => Projection != null;
    public MatrixTransform? Projection { get; } = reflect ? new MatrixTransform() : null;
    public Thickness Offset { get; private set => SetProperty(ref field, value); }
    public double Pulse { get; set => SetProperty(ref field, value); }
    public double Shade
    {
        get;
        private set
        {
            if (SetProperty(ref field, value)) OnPropertyChanged(nameof(ReflectionShade));
        }
    }

    public double ReflectionShade => 1 - (1 - Shade) * Math.Sqrt(.4);

    static Bitmap? Artwork(MenuTheme theme, Song song) =>
        theme.Picture(song.Cover ?? song.Background ?? "no_cover.svg");

    public static Cover[] Requests(MenuTheme theme, double height, Upcoming[] rows,
        bool stacked, Func<Request, ICommand> choose)
    {
        List<Cover> covers = [];
        for (int i = Math.Min(9, rows.Length) - 1; i >= 0; i--)
        {
            var entry = rows[i].Entry;
            if (Artwork(theme, entry.Song) is not { } image) continue;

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

            double aspect = image.Size.Width / image.Size.Height;
            double w = .08 * Width * scale * Math.Min(1, aspect);
            double h = w / aspect;
            covers.Add(new Cover(image, entry.Song.Caption, choose(entry), w, h, i)
            {
                Offset = new Thickness(center - w / 2, bottom - h, 0, 0)
            });
        }
        return covers.ToArray();
    }

    public static Cover[] Carousel(MenuTheme theme, double height, SongBrowser picker, Func<int, ICommand> choose)
    {
        List<Cover> covers = [];
        int first = Math.Max(0, picker.Index - 2);
        int last = Math.Min(picker.Count - 1, picker.Index + 5);
        for (int i = first; i <= last; i++)
        {
            var song = picker.Visible[i];
            if (Artwork(theme, song) is not { } image) continue;
            double aspect = image.Size.Width / image.Size.Height;
            double w = .17 * Width * Math.Min(1, aspect);
            var cover = new Cover(image, song.Caption, choose(i), w, w / aspect, i, reflect: true);
            cover.Place(picker.Index, height, picker.Focus == SongBrowser.Row.Songs && i == picker.Index);
            covers.Add(cover);
        }
        return covers.ToArray();
    }

    public void Place(double cursor, double screenHeight, bool focused)
    {
        double position = Index - cursor + .5;
        double light = focused ? 1 : .4 + .6 * Highlight(position);
        Shade = 1 - Math.Sqrt(light);

        double scale = Camera / (Camera - Depth(position));
        double x = Slot * (position - 1) * Width;
        double y = screenHeight / 2;
        Offset = new Thickness(Width / 2 + x * scale - ImageWidth / 2, y + y * scale - ImageHeight, 0, 0);

        // Project about the center of the bottom edge. The denominator
        // changes across a tilted cover, giving each edge its own depth.
        double angle = -Math.Atan2(Depth(position + .5) - Depth(position - .5), Slot);
        double slope = Math.Sin(angle) / (Width * (Camera - Depth(position)));
        Projection!.Matrix = new Matrix(
            scale * (Math.Cos(angle) - x * slope), -scale * y * slope, slope,
            0, scale, 0,
            0, 0, 1);
    }

    static double Depth(double position) => -.5 + .3 * Highlight(position);

    static double Highlight(double position)
    {
        double t = Math.Clamp(1 - Math.Abs(position) / 3.5, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
