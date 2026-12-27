using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Karaokous;
using SkiaSharp;
using static SDL2.SDL;
using static SDL2.SDL.SDL_Keycode;

// Drive the same key handlers and screenshot command as a real user.
// All input is queued before the first frame so the tint always starts at zero.
internal static class MenuFrames
{
    public static void Capture(string folder, string library)
    {
        Directory.CreateDirectory(folder);
        CreateLibrary(library);

        // Paths shows the profile's subdirectories. Give it an empty, stable list.
        Storage.UserProfile = Directory.CreateDirectory(Path.Combine(library, "empty")).FullName;
        SDL_SetMainReady();
        SDL_SetHint("SDL_AUDIODRIVER", "dummy");
        SDL_SetHint("SDL_VIDEODRIVER", "dummy");
        SDL_SetHint("SDL_RENDER_DRIVER", "software");
        if (SDL_Init(SDL_INIT_VIDEO | SDL_INIT_AUDIO) != 0) throw new IOException(SDL_GetError());

        try
        {
            foreach (string theme in Assets.Themes())
                CaptureTheme(folder, library, theme);
        }
        finally { SDL_Quit(); }
    }

    static void CreateLibrary(string library)
    {
        // Previews are disabled. The catalog only needs the track to exist.
        File.WriteAllBytes(Path.Combine(library, "silence.wav"), []);
        File.WriteAllText(Path.Combine(library, "song.txt"), """
            #TITLE:Acceptance Test
            #ARTIST:Studio
            #BPM:120
            #AUDIO:silence.wav
            #BACKGROUND:back.png
            : 0 16 3 Test
            E
            """);

        using var image = new SKBitmap(1366, 768);
        image.Erase(new SKColor(81, 102, 128));
        using (var file = File.Create(Path.Combine(library, "back.png")))
            image.Encode(file, SKEncodedImageFormat.Png, 100);
    }

    static void CaptureTheme(string folder, string library, string theme)
    {
        string prefix = theme.Replace("performous+ (", "").TrimEnd(')').ToLowerInvariant();
        void Capture(string name, params SDL_Keycode[] keys)
        {
            var settings = new Settings
            {
                Theme = theme,
                Folders = [library],
                Port = 0,
                Normalize = false,
                Preview = false
            };

            using var host = DesktopHost.Create(settings);
            host.Start();
            try
            {
                host.Services.GetRequiredService<BackgroundJobs>().InitialLoad.GetAwaiter().GetResult();
                if (host.Services.GetRequiredService<Catalog>().Songs.Length != 1)
                    throw new InvalidDataException("Missing menu fixture");

                var desktop = host.Services.GetRequiredService<Desktop>();
                foreach (var key in keys) Press(key);
                Press(SDLK_PRINTSCREEN);
                Push(new SDL_Event { type = SDL_EventType.SDL_QUIT });
                desktop.Run(openBrowser: false, play: null);
            }
            finally { host.StopAsync().GetAwaiter().GetResult(); }

            string screenshot = Directory.GetFiles(Storage.Home, "karaokous-*.png").Single();
            File.Move(screenshot, Path.Combine(folder, $"{prefix}-{name}.png"), overwrite: true);
        }

        Capture("home");
        Capture("playlist", SDLK_DOWN);
        Capture("config", SDLK_DOWN, SDLK_DOWN);
        Capture("quit", SDLK_UP);
        Capture("wrap", SDLK_UP, SDLK_DOWN);

        SDL_Keycode[] configure = [SDLK_DOWN, SDLK_DOWN, SDLK_RETURN];
        SDL_Keycode[] game = [.. configure, SDLK_RETURN];
        SDL_Keycode[] audio = [.. configure, SDLK_DOWN, SDLK_DOWN, SDLK_DOWN, SDLK_RETURN];
        Capture("options", configure);
        Capture("last-option", [.. configure, SDLK_DOWN, SDLK_DOWN, SDLK_DOWN, SDLK_DOWN]);
        Capture("game", game);
        Capture("game-highlight", [.. game, SDLK_DOWN]);
        Capture("game-last", [.. game, .. Enumerable.Repeat(SDLK_DOWN, 8)]);
        Capture("graphic", [.. configure, SDLK_DOWN, SDLK_RETURN]);
        Capture("devices", [.. configure, SDLK_DOWN, SDLK_DOWN, SDLK_RETURN]);
        Capture("audio", audio);
        Capture("audio-last", [.. audio, SDLK_DOWN, SDLK_DOWN, SDLK_DOWN]);
        Capture("paths", [.. configure, SDLK_DOWN, SDLK_DOWN, SDLK_DOWN, SDLK_DOWN, SDLK_RETURN]);

        // The real playlist picks a random background on entry. Supply just
        // one image in this temporary profile so every capture is repeatable.
        string art = Directory.CreateDirectory(Path.Combine(Storage.Home, "themes", theme, "backgrounds")).FullName;
        File.Copy(Assets.Find(theme, "backgrounds/blue_band.svg")!, Path.Combine(art, "blue_band.svg"));
        File.Delete(Path.Combine(Storage.Home, "queue.json"));
        Capture("queue", SDLK_DOWN, SDLK_RETURN);

        Capture("browser", SDLK_RETURN);
        Capture("sort", SDLK_RETURN, SDLK_DOWN, SDLK_RIGHT);
        Capture("filter", SDLK_RETURN, SDLK_DOWN, SDLK_RIGHT, SDLK_DOWN, SDLK_RIGHT);
        Capture("details", SDLK_RETURN, SDLK_UP, SDLK_UP);
        Capture("request", SDLK_RETURN, SDLK_UP);

        // These are separate requests for the same recording. Persist them
        // once and let each new host restore the list on startup.
        var queue = new Playlist(new Settings());
        var song = new Song(Path.Combine(library, "song.txt"), "Studio", "Acceptance Test", "silence.wav");
        foreach (string singer in new[] { "Jo", "Lena", "Sam", "Mia", "Max", "Ari", "Rin", "Leo" })
            queue.Add(song, 200, singer);

        SDL_Keycode[] playlist = [SDLK_DOWN, SDLK_RETURN];
        Capture("queued-browser", SDLK_RETURN);
        Capture("browser-popup", SDLK_RETURN, SDLK_UP, SDLK_RETURN);
        Capture("browser-view", SDLK_RETURN, SDLK_UP, SDLK_RETURN, SDLK_DOWN, SDLK_DOWN);
        Capture("queued", playlist);
        Capture("queued-actions", [.. playlist, SDLK_DOWN, SDLK_RIGHT]);
        Capture("queued-options", [.. playlist, SDLK_LEFT]);
        Capture("queued-end", [.. playlist, .. Enumerable.Repeat(SDLK_DOWN, 8)]);

        File.Delete(Path.Combine(Storage.Home, "queue.json"));
        string chart = Path.Combine(library, "song.txt");
        string solo = File.ReadAllText(chart);
        WriteParts(chart, "Mira", "Leo");
        Capture("duet", SDLK_RETURN, SDLK_RETURN);
        Capture("duet-track", SDLK_RETURN, SDLK_RETURN, SDLK_DOWN, SDLK_RIGHT);
        Capture("duet-quit", SDLK_RETURN, SDLK_RETURN, SDLK_DOWN, SDLK_DOWN);

        WriteParts(chart, "Mira", "Leo", "Sam", "Bea");
        Capture("group", SDLK_RETURN, SDLK_RETURN);
        Capture("group-track", SDLK_RETURN, SDLK_RETURN, SDLK_DOWN, SDLK_RIGHT);
        WriteParts(chart, "Mira", "Leo", "Sam", "Sam", "Bea");
        Capture("group-odd", SDLK_RETURN, SDLK_RETURN);
        File.WriteAllText(chart, solo);

        CapturePause(folder, theme, prefix, chart);
        CaptureNotices(folder, theme, prefix);
    }

    static void WriteParts(string chart, params string[] singers)
    {
        var lines = new List<string>
        {
            "#TITLE:Acceptance Test", "#ARTIST:Studio", "#BPM:120",
            "#AUDIO:silence.wav", "#BACKGROUND:back.png"
        };
        for (int i = 0; i < singers.Length; i++) lines.Add($"#P{i + 1}:{singers[i]}");
        for (int i = 0; i < singers.Length; i++)
        {
            lines.Add($"P {i + 1}");
            lines.Add(": 0 16 3 Test");
        }
        lines.Add("E");
        File.WriteAllLines(chart, lines);
    }

    static void CapturePause(string folder, string theme, string prefix, string chart)
    {
        var settings = new Settings { Theme = theme };
        using var canvas = new Canvas(settings);
        using var stage = new StageView(canvas, settings, Charts.Read(chart).Song);
        var menu = new PauseMenu(canSkip: true);

        // A fixed clock keeps the progress bar identical across captures.
        foreach (string name in new[] { "resume", "restart", "skip", "abort", "quit" })
        {
            canvas.Begin();
            stage.DrawBackground(42);
            stage.DrawClock(42, 120);
            menu.Draw(canvas);
            canvas.Screenshot(Path.Combine(folder, $"{prefix}-pause-{name}.png"));
            canvas.Present();
            menu.Move(1);
        }
    }

    static void CaptureNotices(string folder, string theme, string prefix)
    {
        using var canvas = new Canvas(new Settings { Theme = theme });
        using var notice = new WebserverNotice();
        var lan = new GuestAddress("192.0.2.1:8000", "");
        var local = new GuestAddress("127.0.0.1:8000", "");

        void Draw(string name, GuestAddress address, bool home)
        {
            canvas.Begin();
            canvas.DrawMenuBackground(0);
            canvas.Background(canvas.Image(home ? "intro_sing.svg" : "intro_configure.svg"));
            notice.Draw(canvas, address, showCode: home);
            canvas.Screenshot(Path.Combine(folder, $"{prefix}-{name}.png"));
            canvas.Present();
        }

        Draw("guest-qr", lan, home: true);
        Draw("guest-settings", lan, home: false);
        Draw("guest-local", local, home: true);
    }

    static void Press(SDL_Keycode key)
    {
        var input = new SDL_Event { type = SDL_EventType.SDL_KEYDOWN };
        input.key.keysym.sym = key;
        Push(input);
    }

    static void Push(SDL_Event input)
    {
        if (SDL_PushEvent(ref input) != 1) throw new IOException(SDL_GetError());
    }
}
