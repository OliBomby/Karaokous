namespace Karaoke;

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
    bool camera;
    nint blur;

    public Song Song { get; }
    public AudioPlayer Audio { get; }
    public int Gap => settings.Gaps.GetValueOrDefault(Song.File);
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
        background = song.Background ?? (chart == null ? "songs_bg_default.svg" :
            Assets.Files(settings.Theme, "backgrounds").OrderBy(_ => Random.Shared.Next()).FirstOrDefault());
        if (chart != null) lyrics = new(canvas, parts, settings);
        try { Audio = new(settings, song, parts.FirstOrDefault(), start, chart == null); }
        catch
        {
            lyrics?.Dispose();
            throw;
        }
        OpenVideo();
    }

    void OpenVideo()
    {
        video?.Dispose();
        video = null;
        try
        {
            if (camera)
            {
                string device = settings.Camera.Length > 0 ? settings.Camera :
                    OperatingSystem.IsLinux() ? "/dev/video0" : "0";
                video = new Video(device, 0, true);
            }
            else if (settings.Video && Song.Video != null)
                video = new Video(Song.Video, Position + Song.VideoGap);
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); }
    }

    public void ToggleCamera()
    {
        camera = !camera;
        OpenVideo();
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
        if (!camera) OpenVideo();
    }

    public void Jump(int direction)
    {
        double t = Position;
        double[] sections = chart?.Sections ?? [];
        var target = direction > 0 ? sections.FirstOrDefault(s => s > t + .5, t + 5)
            : sections.LastOrDefault(s => s < t - 2, t - 5);
        Seek(target);
    }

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

    public void Draw()
    {
        double t = Position;
        var still = canvas.Image(background);
        canvas.Background(still);
        if (video != null)
        {
            video.Update(canvas, t + Song.VideoGap);
            if (video.Frame != null) DrawVideo(video.Frame);
        }
        if (chart == null) return;

        double aspect = still?.Aspect ?? Canvas.Width / canvas.Height;
        double y = Canvas.Width * (.5 / Math.Clamp(aspect, 1.33, 2.35) + .2);
        void DrawBorder(bool top)
        {
            var border = canvas.Image(top ? "sing_bg_top.svg" : "sing_bg_bottom.svg");
            if (border == null) return;
            double h = Canvas.Width / border.Aspect;
            canvas.Draw(border, 0, canvas.Height / 2 + (top ? -y : y - h), Canvas.Width, h);
        }

        DrawBorder(true);
        DrawBorder(false);

        double lyricTime = t - Gap * .001;
        lyrics!.Draw(lyricTime);
        DrawClock(t, NextLine(lyricTime) - lyricTime);
        canvas.Text.Label("sing-songinfo", Song.Caption, 7, canvas.Height - 13.66);
    }

    void DrawClock(double time, double wait)
    {
        const double width = Canvas.Width * .4;
        var track = canvas.Image("sing_progressbg.svg");
        var fill = canvas.Image("sing_progressfg.svg");
        double height = width / (track?.Aspect ?? 12.5);
        double fraction = Audio.Duration > 0 ? Math.Clamp(time / Audio.Duration, 0, 1) : 0;
        canvas.Draw(track, 0, 0, width, height);
        double x = width * (.98 * fraction - .99);
        if (fill != null && fraction > 0)
        {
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
        int seconds = (int)Math.Max(0, time);
        var prompt = double.IsFinite(wait) && wait > 4 ? "   ENTER to skip instrumental break" :
            !double.IsFinite(wait) && settings.Autoplay ? "   Autoplay enabled" : "";
        canvas.Text.Label("sing_timetxt", $"{seconds / 60:00}:{seconds % 60:00}{prompt}", width, height / 2, 790);
    }

    void DrawVideo(Texture frame)
    {
        if (settings.Bars == 0) canvas.Box(0, 0, Canvas.Width, canvas.Height, 255);
        if (settings.Bars == 3 && Math.Abs(frame.Aspect * canvas.Height - Canvas.Width) > 1)
        {
            if (blur == 0)
                blur = SDL_CreateTexture(canvas.Renderer, SDL_PIXELFORMAT_ARGB8888, 2, 48, 32);
            if (blur != 0 && SDL_SetRenderTarget(canvas.Renderer, blur) == 0)
            {
                SDL_RenderCopy(canvas.Renderer, frame.Handle, 0, 0);
                SDL_SetRenderTarget(canvas.Renderer, 0);
                SDL_RenderCopy(canvas.Renderer, blur, 0, 0);
            }
        }
        if (settings.Bars >= 2) canvas.Box(0, 0, Canvas.Width, canvas.Height, 135);
        canvas.Background(frame, false);
    }

    public void Dispose()
    {
        if (blur != 0) SDL_DestroyTexture(blur);
        lyrics?.Dispose();
        video?.Dispose();
        Audio.Dispose();
    }
}
