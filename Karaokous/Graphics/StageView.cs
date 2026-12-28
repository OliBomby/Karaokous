using SkiaSharp;

namespace Karaokous;

/// <summary>
/// Draws the background, video and clock shared by the part picker, previews and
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
    VideoBlur? stillBlur;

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

        var mode = (VideoBars)settings.Bars;
        video?.Update(canvas, time + song.VideoGap, mode == VideoBars.Blurred);

        if (video?.Frame is { } frame)
        {
            if (frame.Width * canvas.PixelHeight != frame.Height * canvas.PixelWidth)
                DrawBars(video.Backdrop, frame.Aspect, mode);

            canvas.Background(frame, crop: false);
            return;
        }

        // Avoid decoding a song's photo on the render thread just to cover
        // the few frames while its preview movie is starting.
        if (preview && video != null)
        {
            canvas.Background(canvas.Image("songs_bg_default.svg"));
            return;
        }

        var still = canvas.Image(background);

        if (preview || still == null || still.Aspect * canvas.Height <= Canvas.Width)
        {
            canvas.Background(still);
            return;
        }

        // Wide stills leave the same top and bottom bars as movies.
        if (mode is VideoBars.Background or VideoBars.Darkened)
        {
            canvas.LetterboxStill(still, darken: mode == VideoBars.Darkened);
            return;
        }

        if (mode == VideoBars.Blurred)
        {
            if (stillBlur == null)
            {
                stillBlur = new VideoBlur();
                stillBlur.Update(still.Pixels, still.Width, still.Height);
            }

            canvas.Background(stillBlur.Image, displayAspect: still.Aspect);
        }

        canvas.Background(still, crop: false);
    }

    /// <summary>Draws elapsed time, the progress indicator and any cue countdown.</summary>
    /// <param name="time">Elapsed song time in seconds.</param>
    /// <param name="duration">Length in seconds used to position the progress fill.</param>
    /// <param name="wait">Seconds until the next cue, or positive infinity if there are no further lyrics.</param>
    /// <param name="autoplay">Whether this performance can continue with a random playlist song.</param>
    public void DrawClock(double time = 0, double duration = 0, double wait = 0, bool autoplay = false)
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
        else if (!double.IsFinite(wait) && autoplay)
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
    void DrawBars(StageImage? backdrop, double aspect, VideoBars mode)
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

        canvas.Background(canvas.Image(background));

        if (mode is VideoBars.Darkened or VideoBars.Blurred)
            canvas.Dim(135);
    }

    public void Dispose()
    {
        if (!preview)
            canvas.StopDrawing();

        stillBlur?.Dispose();
        progress?.Dispose();
        video?.Dispose();
    }
}
