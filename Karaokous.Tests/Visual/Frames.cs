using static SDL2.SDL;

namespace Karaokous.Tests;

/// <summary>
/// The same windowless renderer serves the desktop. Fix both its physical
/// dimensions and the playback clock so the lyrics land on known pixels.
/// </summary>
internal static class Frames
{
    static Phrase Line(double start, params string[] pieces) => new(pieces.Select((text, i) =>
        new Syllable(start + i * .5, start + (i + 1) * .5, text)).ToArray());

    static readonly Part Solo = new("One", [
        Line(4, "Light", " up", " the", " sky"),
        Line(6, "Sing", " with", " me!"),
        Line(10, "Night", " falls")
    ]);

    public static void Capture(string folder, string temp)
    {
        Directory.CreateDirectory(folder);

        var theme = Directory.CreateDirectory(Path.Combine(Storage.Home, "themes", "custom"));
        const string file = "sing_lyricshighlight.svg";
        var highlight = File.ReadAllText(Assets.Find("default", file)!).Replace("#03fcf8", "#ffbb44");

        File.WriteAllText(Path.Combine(theme.FullName, file), highlight);

        var audio = Path.Combine(temp, "silence.wav");
        using var silence = MediaTools.Ffmpeg("-f", "lavfi", "-i", "anullsrc=cl=stereo", "-t", "18", audio);

        silence.WaitForExit();

        if (silence.ExitCode != 0)
            throw new IOException("Could not make silent fixture");

        SDL_SetMainReady();
        SDL_SetHint("SDL_AUDIODRIVER", "dummy");

        if (SDL_Init(SDL_INIT_AUDIO) != 0)
            throw new IOException(SDL_GetError());

        try
        {
            foreach (string name in Assets.Themes())
                Render(new Settings { Theme = name, Normalize = false }, folder, audio);
        }
        finally
        {
            SDL_Quit();
        }
    }

    static void Render(Settings settings, string folder, string audio)
    {
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        string prefix = settings.Theme.Replace("performous+ (", "").TrimEnd(')').ToLowerInvariant();
        using var metrics = new StreamWriter(Path.Combine(folder, prefix + "-metrics.txt"));

        foreach (var name in new[] { "sing_lyricscurrent", "sing_lyricsnext", "sing_timetxt", "sing-songinfo", "mainmenu_option" })
        {
            var style = canvas.Text.StyleFor(name);
            var notes = Line(0, "Light", " up", " the", " sky", "  ", "AW", "ay", "!", " café", " 夜", "空", " 한").Notes;
            var bounds = canvas.Text.Measure(notes, style);

            for (int i = 0; i < notes.Length; i++)
            {
                var glyph = canvas.Text.Raster(notes[i].Text, style, true);
                metrics.WriteLine($"{name} {notes[i].Text,-6} {bounds[i].X,8:F2} {glyph.Advance,7:F2} {glyph.Height,7:F2}");
            }
        }

        void Background()
        {
            surface.Begin(new SkiaSharp.SKColor(48, 69, 91));
        }

        void Save(string name)
        {
            surface.Screenshot(Path.Combine(folder, $"{prefix}-{name}.png"));
            canvas.End();
        }

        void Sample(string name, double time, params Part[] parts)
        {
            Background();

            using var lyrics = new Lyrics(canvas, parts.Length == 0 ? [Solo] : parts, settings);
            lyrics.Draw(time);
            Save(name);
        }

        Background();

        string backdrop = Path.ChangeExtension(audio, ".png");

        surface.Screenshot(backdrop);

        var song = new Song("test.txt", "Studio", "Acceptance Test", audio) { Background = backdrop, End = 18 };

        using (var stage = new Stage(canvas, settings, song, new([Solo], []), [Solo], 0))
        {
            stage.Audio.Pause(true);

            foreach (var t in new[] { 1.0, 5.25, 6.25, 13.0 })
            {
                stage.Seek(t);
                surface.Begin();
                stage.Draw();
                Save("stage-" + (int)(100 * t));
            }
        }

        // Exercise both the bottom default and the centered position.
        settings.Centered = false;
        Sample("lift", 3.73);
        Sample("onset", 4);
        Sample("asian", 5.4);
        Sample("slide", 6.2);
        Sample("gap", 8.5);
        settings.Progressive = false;
        Sample("western", 5.4);
        settings.Progressive = true;
        settings.Centered = true;
        Sample("center", 5.4);
        settings.Centered = false;
        settings.Shadow = false;
        Sample("ink", 5.4);
        settings.Shadow = true;

        var wide = new Part("Two", [Line(3, "This", " deliberately", " long", " phra", "se", " wraps", " onto", " the", " next", " row", " when", " space", " is", " tight.")]);

        Sample("wrap", 4.1, wide);
        settings.Wrap = false;
        Sample("shrink", 4.1, wide);
        settings.Wrap = true;
        Sample("duet", 5.4, Solo, wide);
        Sample("grid", 5.4, Solo, wide, wide, Solo);

        Sample("cjk", 5.3, new Part("CJK", [
            Line(4, "夜", "空", "を", "見", "上", "げ", "て"),
            Line(7.5, "별", "빛", "과", " 함께", "  星", "空")]));
        Sample("unicode", 5.3, new Part("Latin", [
            Line(4, "Café", " A\u0301", " Noël", " Łódź", " Ångström"),
            Line(7, "Καλη", "μέρα", " Мир")]));
        Sample("rtl", 5.3, new Part("RTL", [Line(4, "مرحبا", " يا", " عالم"), Line(6, "שלום", " עולם")]));

        Background();
        canvas.Background(canvas.Image("intro_bg.svg"));
        canvas.Background(canvas.Image("intro_sing.svg"));

        var logo = canvas.Image("logo.svg") ?? throw new Exception("Missing logo");

        canvas.Draw(logo, 68, 14, logo.Aspect * 136.6, 136.6);
        canvas.Text.Label("mainmenu_option_selected", "Perform", 205, 250);
        canvas.Text.Label("mainmenu_option", "Playlist", 205, 339);
        canvas.Text.Label("mainmenu_comment", "Start performing!", 27, canvas.Height - 38);
        Save("menu");

        Background();
        canvas.Background(canvas.Image("songs_bg_default.svg"));
        canvas.Background(canvas.Image("songs_bg.svg"));

        // Preserve the original sprite sampling fixture. The real browser
        // is exercised separately through its Avalonia window in MenuFrames.
        using (var strip = SvgArt.Render(Assets.Find(settings.Theme, "instruments.svg")!, canvas.Text.Fonts))
        {
            using var first = new SkiaSharp.SKBitmap();

            if (strip == null || !strip.ExtractSubset(first, SkiaSharp.SKRectI.Create(strip.Width / 8, strip.Height)))
                throw new InvalidDataException("Missing instrument icon");

            using var icon = new StageImage(first);

            foreach (int left in new[] { 1175, 1138 })
                canvas.Draw(icon, left, 27, 123, 123);
        }

        canvas.Text.Label("songs_song", "Studio • Acceptance Test", 683, 500, center: true);
        canvas.Text.Label("songs_order", "Artist", 683, 556, center: true);
        Save("browser");

        foreach (var (w, h) in new[] { (960, 540), (1280, 960), (1920, 1080) })
        {
            surface.Resize(w, h);
            Sample($"size-{w}", 5.4);
            Sample($"duet-{w}", 5.4, Solo, wide);
        }
    }
}
