using System.Text;
using SkiaSharp;
using static Karaokous.AssNative;

namespace Karaokous;

/// <summary>One native track per performance. libass owns all masks until its next render call.</summary>
internal sealed class AssRenderer : IDisposable
{
    readonly nint library, renderer, track;
    SKImage? frame;
    SKRect bounds;
    int width, height;

    public AssRenderer(string script, string theme, string? folder)
    {
        try
        {
            library = Check(ass_library_init());
            ass_set_extract_fonts(library, 1);
            if (folder != null && Directory.Exists(Path.Combine(folder, "fonts")))
                ass_set_fonts_dir(library, Path.Combine(folder, "fonts"));

            byte[] data = Encoding.UTF8.GetBytes(script + '\0');
            track = Check(ass_read_memory(library, data, (nuint)data.Length - 1, 0));
            renderer = Check(ass_renderer_init(library));
            ass_set_fonts(renderer, Assets.Find(theme, "fonts/FreeSans.ttf"), "Arial", 1, 0, 1);
        }
        catch
        {
            Dispose();
            throw;
        }

        static nint Check(nint handle) => handle != 0 ? handle :
            throw new InvalidDataException("Unable to initialize the subtitle track.");
    }

    public unsafe void Draw(Canvas canvas, double time)
    {
        bool resized = width != canvas.PixelWidth || height != canvas.PixelHeight;
        if (resized)
        {
            width = canvas.PixelWidth;
            height = canvas.PixelHeight;
            ass_set_frame_size(renderer, width, height);
        }

        var images = ass_render_frame(renderer, track, (long)Math.Round(time * 1000), out int changed);
        if (resized || changed != 0)
        {
            frame?.Dispose();
            frame = Composite(images);
        }
        if (frame != null)
            canvas.Draw(frame, bounds, 1);
    }

    unsafe SKImage? Composite(Image* images)
    {
        // Only upload the occupied rectangle. A static caption can reuse it for many frames.
        int left = width, top = height, right = 0, bottom = 0;
        for (var image = images; image != null; image = image->Next)
        {
            if (image->Width <= 0 || image->Height <= 0)
                continue;
            left = Math.Min(left, image->X);
            top = Math.Min(top, image->Y);
            right = Math.Max(right, image->X + image->Width);
            bottom = Math.Max(bottom, image->Y + image->Height);
        }
        if (right <= left || bottom <= top)
            return null;

        bounds = new SKRect(left, top, right, bottom);
        using var surface = SKSurface.Create(new SKImageInfo(right - left, bottom - top));
        surface.Canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint();
        for (var image = images; image != null; image = image->Next)
        {
            int w = image->Width, h = image->Height;
            if (w <= 0 || h <= 0)
                continue;

            // libass supplies a coverage mask and RRGGBB plus inverse alpha.
            uint rgba = image->Color;
            paint.Color = new SKColor((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)~rgba);
            using var mask = new SKBitmap(w, h, SKColorType.Alpha8, SKAlphaType.Premul);
            byte* target = (byte*)mask.GetPixels();
            for (int y = 0; y < h; y++)
                Buffer.MemoryCopy(image->Bitmap + y * image->Stride, target + y * mask.RowBytes, w, w);
            surface.Canvas.DrawBitmap(mask, image->X - left, image->Y - top, new SKSamplingOptions(), paint);
        }
        return surface.Snapshot();
    }

    public void Dispose()
    {
        frame?.Dispose();
        if (renderer != 0)
            ass_renderer_done(renderer);
        if (track != 0)
            ass_free_track(track);
        if (library != 0)
            ass_library_done(library);
    }
}
