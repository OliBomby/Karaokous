namespace Karaokous;

// A performance and a browser preview share the same playback clock. Only
// a performance needs the lyric layout, the timer and the grade-free ending.
internal sealed class Stage : IDisposable
{
    readonly Canvas canvas;
    readonly Settings settings;
    readonly Chart? chart;
    readonly string? background;
    readonly Part[] parts;
    readonly double contrast;
    readonly Lyrics? lyrics;
    Video? video;
    nint blur;

    public Song Song { get; }
    public AudioPlayer Audio { get; }
    public int Gap => settings.Gaps.GetValueOrDefault(Song.File);
    // The global video delay shifts the entire stage. The per-song gap
    // then adjusts only lyrics relative to that stage clock.
    public double Position => Audio.Position - settings.VideoDelayMs * .001;

    public Stage(Canvas canvas, Settings settings, Song song, Chart? chart, Part[] parts, double start)
    {
        this.canvas = canvas;
        this.settings = settings;
        this.chart = chart;
        this.parts = parts;
        Song = song;
        if (chart != null && Assets.Find(settings.Theme, "sing_progressfg.svg") is string file)
            contrast = (double?)System.Xml.Linq.XElement.Load(file).Attribute("data-contrast") ?? 0;
        background = song.Background ?? FallbackBackground();
        if (chart != null) lyrics = new Lyrics(canvas, parts, settings);

        try
        {
            Audio = new AudioPlayer(settings, song, parts.FirstOrDefault(), start, preview: chart == null);
        }
        catch
        {
            lyrics?.Dispose();
            throw;
        }
        OpenVideo();
    }

    string? FallbackBackground()
    {
        if (chart == null) return "songs_bg_default.svg";
        return Assets.Files(settings.Theme, "backgrounds")
            .OrderBy(_ => Random.Shared.Next())
            .FirstOrDefault();
    }

    void OpenVideo()
    {
        video?.Dispose();
        video = null;
        try
        {
            if (settings.Video && Song.Video != null)
                video = new Video(Song.Video, Position + Song.VideoGap);
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); }
    }

    public void AdjustGap(int? change)
    {
        settings.Gaps[Song.File] = change == null ? 0 : Math.Clamp(Gap + change.Value, -60000, 60000);
        Audio.GapMs = Gap;
        settings.Save();
    }

    public void Seek(double t)
    {
        Audio.Seek(Math.Max(0, t));
        OpenVideo();
    }

    public void Jump(int direction)
    {
        // Avoid jumping back to the marker we just crossed. Without a
        // suitable section marker, the same shortcut skips five seconds.
        double time = Position;
        double[] sections = chart?.Sections ?? [];
        double target = direction > 0
            ? sections.FirstOrDefault(section => section > time + .5, time + 5)
            : sections.LastOrDefault(section => section < time - 2, time - 5);

        Seek(target);
    }

    // A line already in progress counts. Take the earliest cue across all singers.
    double NextLine(double time)
    {
        double next = double.PositiveInfinity;
        foreach (var part in parts)
            foreach (var line in part.Lines)
            {
                if (line.End < time) continue;
                next = Math.Min(next, line.Start);
                break;
            }
        return next;
    }

    public bool SkipBreak()
    {
        var next = NextLine(Position - Gap * .001);
        if (!double.IsFinite(next)) return false;
        if (next + Gap * .001 > Position + 4) Seek(next + Gap * .001 - 3);
        return true;
    }

    public void Draw(bool showLyrics = true)
    {
        double time = Position;
        var still = canvas.Image(background);
        canvas.Background(still);
        if (video != null)
        {
            video.Update(canvas, time + Song.VideoGap);
            if (video.Frame != null) DrawVideo(video.Frame);
        }

        // A preview ends here. Menus draw their own labels over the media.
        if (chart == null) return;

        DrawBorders(still?.Aspect ?? Canvas.Width / canvas.Height);
        double lyricTime = time - Gap * .001;
        if (showLyrics) lyrics!.Draw(lyricTime);

        DrawClock(time, NextLine(lyricTime) - lyricTime);
        canvas.Text.Label("sing-songinfo", Song.Caption, 7, canvas.Height - 13.66);
    }

    void DrawBorders(double aspect)
    {
        // The themed masks extend past the background image to cover the
        // top and bottom of the window on different display shapes.
        double offset = Canvas.Width * (.5 / Math.Clamp(aspect, 1.33, 2.35) + .2);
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

    void DrawClock(double time, double wait)
    {
        const double width = Canvas.Width * .4;
        var track = canvas.Image("sing_progressbg.svg");
        var fill = canvas.Image("sing_progressfg.svg");
        double height = width / (track?.Aspect ?? 12.5);
        double fraction = Audio.Duration > 0 ? Math.Clamp(time / Audio.Duration, 0, 1) : 0;
        canvas.Draw(track, 0, 0, width, height);
        if (fill != null && fraction > 0) DrawProgress(fill, width, height, fraction);

        int seconds = (int)Math.Max(0, time);
        string prompt = "";
        if (double.IsFinite(wait) && wait > 4)
            prompt = "   ENTER to skip instrumental break";
        else if (!double.IsFinite(wait) && settings.Autoplay)
            prompt = "   Autoplay enabled";

        string label = $"{seconds / 60:00}:{seconds % 60:00}{prompt}";
        canvas.Text.Label("sing_timetxt", label, width, height / 2, 790);
    }

    void DrawProgress(Texture fill, double width, double height, double fraction)
    {
        double x = width * (.98 * fraction - .99);
        // Slide the theme mask across the track. For contrast masks, brighten
        // the gradient beneath it instead of painting a flat white bar.
        var bounds = new SDL_Rect
        {
            x = (int)(.01 * width * canvas.Scale),
            w = (int)(width * canvas.Scale),
            h = (int)Math.Ceiling(height * canvas.Scale)
        };
        SDL_RenderSetClipRect(canvas.Renderer, ref bounds);
        if (contrast is > 1 and <= 4)
        {
            SDL_SetTextureBlendMode(fill.Handle, SDL_BlendMode.SDL_BLENDMODE_ADD);
            canvas.Draw(fill, x, 0, width, height, .19 * (contrast - 1));
        }
        else canvas.Draw(fill, x, 0, width, height);
        SDL_RenderSetClipRect(canvas.Renderer, IntPtr.Zero);
    }

    void DrawVideo(Texture frame)
    {
        var mode = (VideoBars)settings.Bars;
        if (mode == VideoBars.Black) canvas.Box(0, 0, Canvas.Width, canvas.Height, 255);

        bool hasBars = Math.Abs(frame.Aspect * canvas.Height - Canvas.Width) > 1;
        if (mode == VideoBars.Blurred && hasBars)
        {
            // Downsample and stretch behind the fitted video to soften the bars.
            if (blur == 0)
                blur = SDL_CreateTexture(canvas.Renderer, SDL_PIXELFORMAT_ARGB8888, 2, 48, 32);
            if (blur != 0 && SDL_SetRenderTarget(canvas.Renderer, blur) == 0)
            {
                SDL_RenderCopy(canvas.Renderer, frame.Handle, 0, 0);
                SDL_SetRenderTarget(canvas.Renderer, 0);
                SDL_RenderCopy(canvas.Renderer, blur, 0, 0);
            }
        }

        if (mode >= VideoBars.Darkened) canvas.Box(0, 0, Canvas.Width, canvas.Height, 135);
        canvas.Background(frame, crop: false);
    }

    public void Dispose()
    {
        if (blur != 0) SDL_DestroyTexture(blur);
        lyrics?.Dispose();
        video?.Dispose();
        Audio.Dispose();
    }
}
