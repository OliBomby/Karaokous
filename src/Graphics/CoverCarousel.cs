using static Karaokous.Canvas;

namespace Karaokous;

// The covers curve away from the viewer on either side of the current song.
// Project the two edges separately so their reflections meet at the baseline.
internal static class CoverCarousel
{
    // The theme measures distances in screen widths. Neighboring covers
    // are one slot apart. Positive depth brings a cover toward the viewer.
    const double SlotWidth = .20;
    const double CoverSize = .17;
    public const double CameraDistance = 1.5;
    const double BackDepth = -.5;
    const double ForwardTravel = .3;
    const double MinBrightness = .4;
    const double ReflectionStrength = .4;

    static readonly int[] Triangles = [0, 1, 2, 0, 2, 3];

    public static void Draw(Canvas canvas, Song[] songs, int current, bool focused)
    {
        int first = Math.Max(0, current - 2);
        int last = Math.Min(songs.Length - 1, current + 5);
        for (int i = first; i <= last; i++)
        {
            var song = songs[i];
            var cover = canvas.Image(song.Cover ?? song.Background ?? "no_cover.svg");
            if (cover == null) continue;

            // The curve peaks halfway between the current cover and the previous one.
            double position = i - current + .5;
            double light = focused && i == current
                ? 1
                : MinBrightness + (1 - MinBrightness) * Highlight(position);
            DrawCover(canvas, cover, position, light);
        }
    }

    static double Highlight(double position)
    {
        // Smoothstep flattens the curve at the center and at the back row.
        const double radiusInSlots = 3.5;
        double t = Math.Clamp(1 - Math.Abs(position) / radiusInSlots, 0, 1);
        return t * t * (3 - 2 * t);
    }

    static double Depth(double position) => BackDepth + ForwardTravel * Highlight(position);

    static void DrawCover(Canvas canvas, Texture cover, double position, double light)
    {
        // Follow the slope of the curve across one slot.
        double angle = -Math.Atan2(Depth(position + .5) - Depth(position - .5), SlotWidth);
        double width = CoverSize * Width * Math.Min(1, cover.Aspect);
        double height = width / cover.Aspect;
        double center = (SlotWidth * position - SlotWidth) * Width;

        SDL_FPoint Project(double x, double y)
        {
            double depth = Depth(position) - x * Math.Sin(angle) / Width;
            double scale = CameraDistance / (CameraDistance - depth);
            return new SDL_FPoint
            {
                x = (float)((Width / 2 + (center + x * Math.Cos(angle)) * scale) * canvas.Scale),
                y = (float)((canvas.Height / 2 + (canvas.Height / 2 + y) * scale) * canvas.Scale)
            };
        }

        var quad = new SDL_Vertex[4];
        void Paint(bool reflection)
        {
            // The original reflection fades both brightness and opacity.
            double opacity = reflection ? ReflectionStrength : 1;
            byte shade = (byte)(255 * Math.Sqrt(light * opacity));
            var color = new SDL_Color { r = shade, g = shade, b = shade, a = (byte)(255 * opacity) };

            SDL_Vertex Corner(int u, int v) => new()
            {
                position = Project((u - .5) * width, (v - 1) * (reflection ? -height : height)),
                color = color,
                tex_coord = new SDL_FPoint { x = u, y = v }
            };

            quad[0] = Corner(0, 0);
            quad[1] = Corner(1, 0);
            quad[2] = Corner(1, 1);
            quad[3] = Corner(0, 1);
            SDL_RenderGeometry(canvas.Renderer, cover.Handle, quad, quad.Length, Triangles, Triangles.Length);
        }

        Paint(reflection: false);
        Paint(reflection: true);
    }
}
