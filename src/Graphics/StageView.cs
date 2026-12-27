namespace Karaokous;

// The stage can show a still frame before the singer commits to a part.
// Opening the menu never opens audio or claims a guest's request.
internal sealed class StageView : IDisposable
{
    readonly Canvas canvas;
    readonly Settings settings;
    readonly Song song;
    readonly bool preview;
    readonly string? background;
    readonly double contrast;
    Video? video;
    nint blur;

    public StageView(Canvas canvas, Settings settings, Song song, bool preview = false)
    {
        this.canvas = canvas;
        this.settings = settings;
        this.song = song;
        this.preview = preview;
        background = song.Background ?? (preview ? "songs_bg_default.svg" : Assets.RandomBackground(settings.Theme));
        if (!preview && Assets.Find(settings.Theme, "sing_progressfg.svg") is string file)
            contrast = (double?)System.Xml.Linq.XElement.Load(file).Attribute("data-contrast") ?? 0;
    }

    public bool HasVideo => video != null;

    public void OpenVideo(double time)
    {
        video?.Dispose();
        video = null;
        try
        {
            if (settings.Video && song.Video != null)
                video = new Video(song.Video, time + song.VideoGap);
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); }
    }

    public void DrawReady()
    {
        DrawBackground(Math.Max(0, song.Start));
        DrawClock();
    }

    public void DrawBackground(double time)
    {
        var still = canvas.Image(background);
        canvas.Background(still);
        if (video != null)
        {
            video.Update(canvas, time + song.VideoGap);
            if (video.Frame != null) DrawVideo(video.Frame);
        }

        if (!preview) DrawBorders(still?.Aspect ?? Canvas.Width / canvas.Height);
    }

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

    public void DrawClock(double time = 0, double duration = 0, double wait = 0)
    {
        const double width = Canvas.Width * .4;
        var track = canvas.Image("sing_progressbg.svg");
        var fill = canvas.Image("sing_progressfg.svg");
        double height = width / (track?.Aspect ?? 12.5);
        double fraction = duration > 0 ? Math.Clamp(time / duration, 0, 1) : 0;
        canvas.Draw(track, 0, 0, width, height);
        if (fill != null && fraction > 0) DrawProgress(fill, width, height, fraction);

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

    void DrawProgress(Texture fill, double width, double height, double fraction)
    {
        // The rounded ends each occupy one percent of the track.
        const double endCap = .01;
        const double travel = 1 - 2 * endCap;
        double x = width * (travel * fraction - (1 - endCap));

        // Slide the theme mask across the track. For contrast masks, brighten
        // the gradient beneath it instead of painting a flat white bar.
        var bounds = new SDL_Rect
        {
            x = (int)(endCap * width * canvas.Scale),
            w = (int)(width * canvas.Scale),
            h = (int)Math.Ceiling(height * canvas.Scale)
        };
        SDL_RenderSetClipRect(canvas.Renderer, ref bounds);
        if (contrast is > 1 and <= 4)
        {
            SDL_SetTextureBlendMode(fill.Handle, SDL_BlendMode.SDL_BLENDMODE_ADD);
            const double opacityPerContrastStep = .19;
            canvas.Draw(fill, x, 0, width, height, opacityPerContrastStep * (contrast - 1));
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
                blur = SDL_CreateTexture(canvas.Renderer, SDL_PIXELFORMAT_ARGB8888,
                    (int)SDL_TextureAccess.SDL_TEXTUREACCESS_TARGET, 48, 32);
            var previous = SDL_GetRenderTarget(canvas.Renderer);
            if (blur != 0 && SDL_SetRenderTarget(canvas.Renderer, blur) == 0)
            {
                SDL_RenderCopy(canvas.Renderer, frame.Handle, 0, 0);
                SDL_SetRenderTarget(canvas.Renderer, previous);
                SDL_RenderCopy(canvas.Renderer, blur, 0, 0);
            }
        }

        if (mode >= VideoBars.Darkened) canvas.Box(0, 0, Canvas.Width, canvas.Height, 135);
        canvas.Background(frame, crop: false);
    }

    public void Dispose()
    {
        if (blur != 0) SDL_DestroyTexture(blur);
        video?.Dispose();
    }
}
