using SkiaSharp;

namespace Karaokous;

/// <summary>
/// Draws the background, video and clock shared by the part picker, previews and
/// performance.
/// </summary>
internal sealed class StageView : IDisposable
{
    /// <summary>Horizontal extent of the progress track in stage units.</summary>
    public const double ProgressWidth = Canvas.Width * .4;
    const double EndCap = .01;

    /// <summary>Theme-scaled track height, zero for browser previews.</summary>
    public double ProgressHeight { get; }

    readonly Canvas canvas;
    readonly Settings settings;
    readonly Song song;
    readonly bool preview;
    readonly string? background;
    readonly StageImage? embedded;
    readonly SKImage? progress;
    readonly double contrast;
    VideoPlayer? video;
    VideoBlur? stillBlur;

    /// <summary>Resolves the theme assets and background used by this song.</summary>
    /// <param name="canvas">Stage canvas used to draw the performance.</param>
    /// <param name="settings">Active playback and display preferences.</param>
    /// <param name="song">Song providing media paths and offsets.</param>
    /// <param name="preview">True to use browser artwork and omit the progress bar.</param>
    public StageView(Canvas canvas, Settings settings, Song song, bool preview = false)
    {
        this.canvas = canvas;
        this.settings = settings;
        this.song = song;
        this.preview = preview;
        background = song.Background ?? (preview ? song.Cover : null);
        string media = song.SourceMedia;
        if (background == null && song.Video == null && Charts.IsRecording(media) && !Charts.IsVideo(media))
        {
            using var picture = CoverArt.FromAudio(media);
            if (picture != null)
                embedded = new StageImage(picture);
        }

        if (embedded == null && background == null)
            background = preview ? "songs_bg_default.svg" : Assets.RandomBackground(settings.Theme);

        if (!preview)
            ProgressHeight = ProgressWidth / (canvas.Image("sing_progressbg.svg")?.Aspect ?? 12.5);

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
    /// <param name="time">Playback position in seconds before the video offset.</param>
    public void OpenVideo(double time)
    {
        if (settings.Video && song.Video != null)
        {
            try
            {
                double position = time + song.VideoGap;
                if (video == null)
                    video = new VideoPlayer(song.Video, position);
                else
                    video.Seek(position);
                return;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e.Message);
            }
        }

        video?.Dispose();
        video = null;
    }

    /// <summary>Draws the still stage shown while the singer chooses a part.</summary>
    public void DrawReady()
    {
        DrawBackground(Math.Max(0, song.Start));
        DrawClock();
    }

    /// <summary>Selects the available still or video frame and fills the space around it.</summary>
    /// <param name="time">Playback position in seconds before applying the video offset.</param>
    /// <param name="playing">Whether playback is advancing and may need another animation frame.</param>
    public void DrawBackground(double time, bool playing = false)
    {
        var mode = (VideoBars)settings.Bars;
        video?.Update(canvas, time + song.VideoGap, mode == VideoBars.Blurred);

        if (playing && (!preview || video is { Finished: false }))
            canvas.RequestAnimationFrame();

        if (video == null || video.Opacity < 1)
            DrawStill(mode);

        if (video?.Frame is not { } frame || video.Opacity == 0)
            return;

        using var layer = canvas.VideoLayer(video.Opacity);

        if (mode is VideoBars.Background or VideoBars.Darkened &&
            frame.Width * canvas.PixelHeight != frame.Height * canvas.PixelWidth)
        {
            canvas.Background(canvas.Image(background));

            if (mode == VideoBars.Darkened)
                canvas.Dim(135);
        }

        canvas.Video(frame, video.Backdrop);
    }

    /// <summary>Draws the song artwork both outside the clip and beneath its fades.</summary>
    /// <param name="mode">Treatment of empty space around wide artwork.</param>
    void DrawStill(VideoBars mode)
    {
        var still = embedded ?? canvas.Image(background);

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

    /// <summary>Draws elapsed time, the progress indicator and playback prompts.</summary>
    /// <param name="time">Elapsed song time in seconds.</param>
    /// <param name="duration">Length in seconds used to position the progress fill.</param>
    /// <param name="wait">Seconds until the next cue, or positive infinity if there are no further lyrics.</param>
    /// <param name="autoplay">Whether this performance can continue with a random playlist song.</param>
    public void DrawClock(double time = 0, double duration = 0, double wait = 0, bool autoplay = false)
    {
        var track = canvas.Image("sing_progressbg.svg");
        double fraction = duration > 0 ? Math.Clamp(time / duration, 0, 1) : 0;

        canvas.Draw(track, 0, 0, ProgressWidth, ProgressHeight);

        if (progress != null && fraction > 0)
            DrawProgress(progress, fraction);

        string label = ClockLabel(time, duration, wait, autoplay);

        canvas.Text.Label("sing-songinfo", song.Caption, 7, canvas.Height - 13.66);
        canvas.Text.Label("sing_timetxt", label, ProgressWidth, ProgressHeight / 2, 790);
    }

    internal static string ClockLabel(double time, double duration, double wait, bool autoplay)
    {
        int seconds = (int)Math.Max(0, time);
        bool outro = double.IsPositiveInfinity(wait);
        string prompt = "";

        if ((outro ? duration - time : wait) > 4)
            prompt = outro ? "   ENTER to skip outro" : "   ENTER to skip instrumental break";

        string status = outro && autoplay ? "   Autoplay enabled" : "";
        return $"{seconds / 60:00}:{seconds % 60:00}{prompt}{status}";
    }

    /// <summary>Inverts the fill position, including the rounded caps at each end of the bar.</summary>
    /// <param name="x">Horizontal pointer position in stage units.</param>
    /// <returns>Seek fraction clamped to the range from zero to one.</returns>
    public static double ProgressFraction(double x) =>
        Math.Clamp((x / ProgressWidth - EndCap) / (1 - 2 * EndCap), 0, 1);

    /// <summary>Slides the fill across the track at subpixel precision.</summary>
    /// <param name="fill">Foreground image for the progress bar.</param>
    /// <param name="fraction">Elapsed portion of the song from zero to one.</param>
    void DrawProgress(SKImage fill, double fraction)
    {
        // Let the viewport clip the sliding fill at the left edge.
        double pixels = ProgressWidth * canvas.Scale;
        double x = pixels * (EndCap + (1 - 2 * EndCap) * fraction - 1);
        var bounds = SKRect.Create((float)x, 0, (float)pixels, (float)(ProgressHeight * canvas.Scale));

        // Contrast masks brighten the underlying gradient.
        bool brighten = contrast is > 1 and <= 4;
        double alpha = brighten ? .19 * (contrast - 1) : 1;
        var blend = brighten ? SKBlendMode.Plus : SKBlendMode.SrcOver;

        canvas.Draw(fill, bounds, alpha, blend);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (!preview)
            canvas.StopDrawing();

        stillBlur?.Dispose();
        embedded?.Dispose();
        progress?.Dispose();
        video?.Dispose();
    }
}
