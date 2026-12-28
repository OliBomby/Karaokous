using SkiaSharp;

namespace Karaokous;

/// <summary>
/// Draws the background, borders and clock shared by the part picker, previews and
/// performance.
/// </summary>
internal sealed class StageView : IDisposable
{
    readonly Canvas canvas;
    readonly Settings settings;
    readonly Song song;
    readonly bool preview;
    readonly string? background;
    readonly SKImage? progress;
    readonly double contrast;
    VideoPlayer? video;

    /// <summary>Resolves the theme assets and background used by this song.</summary>
    public StageView(Canvas canvas, Settings settings, Song song, bool preview = false)
    {
        this.canvas = canvas;
        this.settings = settings;
        this.song = song;
        this.preview = preview;
        background = song.Background ?? (preview ? "songs_bg_default.svg" : Assets.RandomBackground(settings.Theme));

        if (!preview && Assets.Find(settings.Theme, "sing_progressfg.svg") is string file)
        {
            using var bitmap = SvgArt.Render(file, canvas.Text.Fonts);

            if (bitmap != null)
                progress = SKImage.FromBitmap(bitmap);

            contrast = (double?)System.Xml.Linq.XElement.Load(file).Attribute("data-contrast") ?? 0;
        }
    }

    public bool HasVideo => video != null;

    /// <summary>Reopens the decoder after a seek, applying the chart's video offset.</summary>
    public void OpenVideo(double time)
    {
        video?.Dispose();
        video = null;

        try
        {
            if (settings.Video && song.Video != null)
                video = new VideoPlayer(song.Video, time + song.VideoGap);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
        }
    }

    /// <summary>Draws the still stage shown while the singer chooses a part.</summary>
    public void DrawReady()
    {
        DrawBackground(Math.Max(0, song.Start));
        DrawClock();
    }

    /// <summary>Selects the available still or video frame and fills the space around it.</summary>
    public void DrawBackground(double time, bool playing = false)
    {
        if (playing && (!preview || video != null))
            canvas.RequestAnimationFrame();

        var still = canvas.Image(background);
        var mode = (VideoBars)settings.Bars;

        video?.Update(canvas, time + song.VideoGap, mode == VideoBars.Blurred);

        if (video?.Frame is { } frame)
        {
            DrawBars(still, video.Backdrop, frame.Aspect, mode);
            canvas.Background(frame, crop: false);
        }
        else
            canvas.Background(still);

        if (!preview)
            DrawBorders(still?.Aspect ?? Canvas.Width / canvas.Height);
    }

    /// <summary>Positions the theme borders for the displayed aspect ratio.</summary>
    void DrawBorders(double aspect)
    {
        // The themed masks extend past the background image to cover the
        // top and bottom of the window on different display shapes.
        const double minAspect = 1.33;
        const double maxAspect = 2.35;
        const double overscan = .2 * Canvas.Width;
        double pictureHeight = Canvas.Width / Math.Clamp(aspect, minAspect, maxAspect);
        double offset = pictureHeight / 2 + overscan;
        double middle = canvas.Height / 2;

        var top = canvas.Image("sing_bg_top.svg");

        if (top != null)
            canvas.Draw(top, 0, middle - offset, Canvas.Width, Canvas.Width / top.Aspect);

        var bottom = canvas.Image("sing_bg_bottom.svg");

        if (bottom != null)
        {
            double height = Canvas.Width / bottom.Aspect;
            canvas.Draw(bottom, 0, middle + (offset - height), Canvas.Width, height);
        }
    }

    /// <summary>Draws elapsed time, the progress indicator and any cue countdown.</summary>
    /// <param name="time">Elapsed song time in seconds.</param>
    /// <param name="duration">Length in seconds used to position the progress fill.</param>
    /// <param name="wait">Seconds until the next cue, or positive infinity if there are no further lyrics.</param>
    public void DrawClock(double time = 0, double duration = 0, double wait = 0)
    {
        const double width = Canvas.Width * .4;
        var track = canvas.Image("sing_progressbg.svg");
        double height = width / (track?.Aspect ?? 12.5);
        double fraction = duration > 0 ? Math.Clamp(time / duration, 0, 1) : 0;

        canvas.Draw(track, 0, 0, width, height);

        if (progress != null && fraction > 0)
            DrawProgress(progress, width, height, fraction);

        int seconds = (int)Math.Max(0, time);
        string prompt = "";

        if (double.IsFinite(wait) && wait > 4)
            prompt = "   ENTER to skip instrumental break";
        else if (!double.IsFinite(wait) && settings.Autoplay)
            prompt = "   Autoplay enabled";

        string label = $"{seconds / 60:00}:{seconds % 60:00}{prompt}";

        canvas.Text.Label("sing-songinfo", song.Caption, 7, canvas.Height - 13.66);
        canvas.Text.Label("sing_timetxt", label, width, height / 2, 790);
    }

    /// <summary>Maps the elapsed fraction to a subpixel clip on the progress fill.</summary>
    void DrawProgress(SKImage fill, double width, double height, double fraction)
    {
        // Slide the foreground across the track, leaving its rounded
        // left cap exposed. Keep the offset fractional in physical pixels.
        const double endCap = .01;
        double pixels = width * canvas.Scale;
        double x = pixels * (endCap + (1 - 2 * endCap) * fraction - 1);
        var bounds = SKRect.Create((float)x, 0, (float)pixels, (float)(height * canvas.Scale));

        // Contrast masks brighten the underlying gradient.
        bool brighten = contrast is > 1 and <= 4;
        double alpha = brighten ? .19 * (contrast - 1) : 1;
        var blend = brighten ? SKBlendMode.Plus : SKBlendMode.SrcOver;

        canvas.DrawProgress(fill, bounds, alpha, blend, (float)(endCap * pixels));
    }

    /// <summary>Applies the selected fill behind a letterboxed or pillarboxed video.</summary>
    void DrawBars(StageImage? still, StageImage? backdrop, double aspect, VideoBars mode)
    {
        // The canvas is already black. Skip the still if an opaque backdrop
        // will completely cover it.
        if (mode == VideoBars.Black)
            return;

        if (mode == VideoBars.Blurred && backdrop != null)
        {
            canvas.Background(backdrop, displayAspect: aspect);
            return;
        }

        canvas.Background(still);

        if (mode is VideoBars.Darkened or VideoBars.Blurred)
            canvas.Dim(135);
    }

    public void Dispose()
    {
        canvas.StopDrawing();
        progress?.Dispose();
        video?.Dispose();
    }
}
