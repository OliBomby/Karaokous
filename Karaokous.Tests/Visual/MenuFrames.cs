using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SkiaSharp;
using static SDL2.SDL;

namespace Karaokous.Tests;

/// <summary>
/// Load the real AXAML pages and send the same routed key events as a user.
/// The test controls the first draw so the background tint starts at zero.
/// </summary>
internal static class MenuFrames
{
    /// <summary>Captures each theme using the same library and a silent audio device.</summary>
    public static async Task Capture(string folder, string library)
    {
        Directory.CreateDirectory(folder);
        CreateLibrary(library);

        // Paths shows the profile's subdirectories. Give it an empty, stable list.
        Storage.UserProfile = Directory.CreateDirectory(Path.Combine(library, "empty")).FullName;

        SDL_SetMainReady();
        SDL_SetHint("SDL_AUDIODRIVER", "dummy");

        if (SDL_Init(SDL_INIT_AUDIO) != 0)
            throw new IOException(SDL_GetError());

        try
        {
            foreach (string theme in Assets.Themes())
                await CaptureTheme(folder, library, theme);
        }
        finally
        {
            SDL_Quit();
        }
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

    static void CheckMenuChanges(IServiceProvider services, Desktop desktop)
    {
        var menus = services.GetRequiredService<MenuPresenter>();
        var home = (HomeViewModel)menus.Page!;
        var originalRows = home.Rows;

        Dispatcher.UIThread.RunJobs();

        if (menus.Page != home || home.Rows != originalRows)
            throw new InvalidOperationException("Idle frame rebuilt the home menu");

        desktop.Scroll(1, menus.Height);
        Dispatcher.UIThread.RunJobs();

        if (menus.Page != home || !home.Rows[1].Selected)
            throw new InvalidOperationException("Scrolling should update the existing home view model");

        var message = new string('A', 141);

        menus.Notifications.Flash(message);

        if (menus.Notifications.Message != message[..140])
            throw new InvalidOperationException("Long notification changed its visible text");

        menus.Notifications.Clear();

        // Commands expire even when the same view model stays on screen.
        originalRows[0].Command.Execute(null);

        if (desktop.Current is not HomeViewModel)
            throw new InvalidOperationException("An old button survived a change of selection");

        // A pointer release can also arrive before the next frame is drawn.
        var currentRows = home.Rows;

        currentRows[1].Command.Execute(null);
        currentRows[0].Command.Execute(null);
        Dispatcher.UIThread.RunJobs();

        if (menus.Page is not PlaylistViewModel playlist)
            throw new InvalidOperationException("Retired button accepted a click");

        // A phone can change the visible queue without any desktop input.
        var queue = services.GetRequiredService<Playlist>();
        var song = services.GetRequiredService<Catalog>().Songs.Single();

        Task.Run(() => queue.Add(song, 200, "Guest")).GetAwaiter().GetResult();
        Dispatcher.UIThread.RunJobs();

        if (menus.Page != playlist || !playlist.Rows[0].Title.Contains("Guest"))
            throw new InvalidOperationException("Guest request did not reach the open playlist");

        queue.Clear();
    }

    static void CheckBrowserChanges(IServiceProvider services, Desktop desktop)
    {
        var menus = services.GetRequiredService<MenuPresenter>();
        var browser = (BrowserViewModel)menus.Page!;
        var motion = new BrowserAnimation();

        motion.Tick(browser, 0);

        var initial = browser.Artwork!.DestinationRect;
        bool moving = motion.Tick(browser, 1);

        if (!moving || browser.Songs[0].Pulse <= 0 || browser.Artwork.DestinationRect == initial)
            throw new InvalidOperationException("Cover pulse or background motion stopped");

        // A persistent view model must drop the previous song's artwork
        // and restore it when the search is cleared.
        desktop.Type("nothing matches this title");
        Dispatcher.UIThread.RunJobs();

        if (menus.Page != browser || browser.Songs.Length != 0 || browser.Artwork != null || browser.Icon != null)
            throw new InvalidOperationException("Empty search retained the previous song");

        if (motion.Tick(browser, 2))
            throw new InvalidOperationException("Empty search kept requesting animation frames");

        desktop.Back();
        Dispatcher.UIThread.RunJobs();

        if (menus.Page != browser || browser.Songs.Length != 1 || browser.Artwork == null || browser.Background != null)
            throw new InvalidOperationException("Clearing search failed to restore the song");
    }

    /// <summary>Drives the menu with key events and waits for each screen's artwork before capturing it.</summary>
    static async Task CaptureTheme(string folder, string library, string theme)
    {
        string prefix = theme.Replace("performous+ (", "").TrimEnd(')').ToLowerInvariant();

        async Task Capture(string name, params Key[] keys)
        {
            var settings = new Settings
            {
                Theme = theme,
                Folders = [library],
                Port = 0,
                Normalize = false,
                Preview = false
            };

            if (name == "group-colors")
                settings.Lyrics.SingerColors = SingerStyleMode.ChartAndGenerated;
            using var host = DesktopHost.Create(settings);
            host.Start();

            try
            {
                host.Services.GetRequiredService<BackgroundJobs>().InitialLoad.GetAwaiter().GetResult();

                if (host.Services.GetRequiredService<Catalog>().Songs.Length != 1)
                    throw new InvalidDataException("Missing menu fixture");

                var desktop = host.Services.GetRequiredService<Desktop>();

                desktop.OpenAsync(openBrowser: false, play: null).GetAwaiter().GetResult();

                var window = host.Services.GetRequiredService<MainWindow>();

                window.Show();

                // Route the entire sequence before the first layout and animation tick.
                foreach (var key in keys)
                    window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });

                Dispatcher.UIThread.RunJobs();

                await host.Services.GetRequiredService<MenuPresenter>().ArtworkReady;
                Dispatcher.UIThread.RunJobs();

                using var captured = new RenderTargetBitmap(PixelSize.FromSize(window.ClientSize, window.RenderScaling));

                window.Capture(captured);
                captured.Save(Path.Combine(folder, $"{prefix}-{name}.png"), PngBitmapEncoderOptions.Default);

                if (name == "home")
                    CheckMenuChanges(host.Services, desktop);
                if (name == "browser")
                    CheckBrowserChanges(host.Services, desktop);

                if (name == "lyrics")
                {
                    var menu = host.Services.GetRequiredService<SettingsViewModel>();
                    Assert.False(menu.Editing);
                    Assert.Null(menu.Value);
                    Assert.Null(menu.Sample);

                    void Press(Key key) => desktop.KeyDown(key, KeyModifiers.None, 768);
                    Press(Key.Down);
                    Press(Key.Enter); // Appearance
                    Press(Key.Right);
                    Assert.Equal(110, settings.LyricSize);
                    for (int i = 0; i < 4; i++)
                        Press(Key.Down);
                    Press(Key.Right);
                    Assert.Equal(89, settings.Lyrics.ShadowOpacity);
                    Press(Key.Left);
                    Press(Key.Left);
                    Assert.Equal(87, settings.Lyrics.ShadowOpacity);
                    desktop.KeyDown(Key.R, KeyModifiers.Control, 768);
                    Assert.Equal(88, settings.Lyrics.ShadowOpacity);
                    desktop.Back();

                    Press(Key.Down);
                    Press(Key.Down);
                    Press(Key.Enter); // Effects
                    Press(Key.Down);
                    desktop.KeyDown(Key.Left, KeyModifiers.None, 768);
                    Assert.Equal(LyricJumpMode.Off, settings.LyricJump);
                    desktop.KeyDown(Key.Left, KeyModifiers.None, 768);
                    Assert.Equal(LyricJumpMode.EverySyllable, settings.LyricJump);

                    desktop.KeyDown(Key.Down, KeyModifiers.None, 768);
                    desktop.KeyDown(Key.Right, KeyModifiers.None, 768);
                    Assert.Equal(6, settings.LyricJumpHeight);
                }

                if (name is "options" or "game" or "lyrics" or "graphic" or "devices" or "audio" or "paths")
                {
                    window.KeyPress(Key.S, RawInputModifiers.Control, PhysicalKey.S, "s");
                    Dispatcher.UIThread.RunJobs();

                    if (host.Services.GetRequiredService<Notifications>().Message != "Settings saved")
                        throw new InvalidOperationException($"Ctrl+S failed on {name}");
                }

                if (name == "lyrics")
                {
                    var saved = Storage.Load<Settings>("settings.json");
                    Assert.Equal(110, saved.LyricSize);
                    Assert.Equal(LyricJumpMode.EverySyllable, saved.LyricJump);
                    Assert.Equal(6, saved.LyricJumpHeight);

                    desktop.KeyDown(Key.R, KeyModifiers.Control, 768);
                    Assert.Equal(5, settings.LyricJumpHeight);
                    desktop.KeyDown(Key.Up, KeyModifiers.None, 768);
                    desktop.KeyDown(Key.R, KeyModifiers.Control, 768);
                    Assert.Equal(LyricJumpMode.GapsOnly, settings.LyricJump);
                    desktop.Back();
                    desktop.KeyDown(Key.Up, KeyModifiers.None, 768);
                    desktop.KeyDown(Key.Up, KeyModifiers.None, 768);
                    desktop.KeyDown(Key.Enter, KeyModifiers.None, 768);
                    desktop.KeyDown(Key.R, KeyModifiers.Control, 768);
                    Assert.Equal(100, settings.LyricSize);
                }

                window.Close();
            }
            finally
            {
                host.StopAsync().GetAwaiter().GetResult();
            }
        }

        await Capture("home");
        await Capture("playlist", Key.Down);
        await Capture("config", Key.Down, Key.Down);
        await Capture("quit", Key.Up);
        await Capture("wrap", Key.Up, Key.Down);

        Key[] configure = [Key.Down, Key.Down, Key.Enter];
        Key[] lyrics = [.. configure, Key.Down, Key.Enter];
        Key[] game = [.. configure, Key.Enter];
        Key[] audio = [.. configure, .. Enumerable.Repeat(Key.Down, 4), Key.Enter];

        await Capture("options", configure);
        await Capture("last-option", [.. configure, .. Enumerable.Repeat(Key.Down, 6)]);
        await Capture("lyrics", lyrics);
        await Capture("lyric-layout", [.. lyrics, Key.Enter]);
        await Capture("lyric-colors", [.. lyrics, Key.Down, Key.Down, Key.Enter, Key.Right]);
        await Capture("lyric-effects", [.. lyrics, .. Enumerable.Repeat(Key.Down, 3), Key.Enter]);
        await Capture("lyric-pronunciation", [.. lyrics, .. Enumerable.Repeat(Key.Down, 4), Key.Enter]);
        await Capture("lyric-combined", [.. lyrics, Key.Enter, Key.Down, Key.Left]);
        await Capture("repositories", [.. configure, .. Enumerable.Repeat(Key.Down, 6), Key.Enter]);
        await Capture("game", game);
        await Capture("game-highlight", [.. game, .. Enumerable.Repeat(Key.Down, 4)]);
        await Capture("game-last", [.. game, .. Enumerable.Repeat(Key.Down, 5)]);
        await Capture("graphic", [.. configure, Key.Down, Key.Down, Key.Enter]);
        await Capture("devices", [.. configure, Key.Down, Key.Down, Key.Down, Key.Enter]);
        await Capture("audio", audio);
        await Capture("menu-volume", [.. audio, Key.Down]);
        await Capture("music-volume", [.. audio, Key.Down, Key.Down]);
        await Capture("audio-last", [.. audio, .. Enumerable.Repeat(Key.Down, 5)]);
        await Capture("paths", [.. configure, .. Enumerable.Repeat(Key.Down, 5), Key.Enter]);

        // The real playlist picks a random background on entry. Supply just
        // one image in this temporary profile so every capture is repeatable.
        string art = Directory.CreateDirectory(Path.Combine(Storage.Home, "themes", theme, "backgrounds")).FullName;

        File.Copy(Assets.Find(theme, "backgrounds/blue_band.svg")!, Path.Combine(art, "blue_band.svg"));
        File.Delete(Path.Combine(Storage.Home, "queue.json"));
        await Capture("queue", Key.Down, Key.Enter);

        await Capture("browser", Key.Enter);
        await Capture("sort", Key.Enter, Key.Up, Key.Right);
        await Capture("filter", Key.Enter, Key.Up, Key.Right, Key.Up, Key.Right);
        await Capture("details", Key.Enter, Key.Up, Key.Up, Key.Up, Key.Up);
        await Capture("request", Key.Enter, Key.Down);

        // These are separate requests for the same recording. Persist them
        // once and let each new host restore the list on startup.
        var queue = new Playlist(new Settings());
        var song = new Song(Path.Combine(library, "song.txt"), "Studio", "Acceptance Test", "silence.wav");

        foreach (string singer in new[] { "Jo", "Lena", "Sam", "Mia", "Max", "Ari", "Rin", "Leo" })
            queue.Add(song, 200, singer);

        Key[] playlist = [Key.Down, Key.Enter];

        await Capture("queued-browser", Key.Enter);
        await Capture("browser-popup", Key.Enter, Key.Down, Key.Enter);
        await Capture("browser-view", Key.Enter, Key.Down, Key.Enter, Key.Down, Key.Down);
        await Capture("queued", playlist);
        await Capture("queued-actions", [.. playlist, Key.Down, Key.Right]);
        await Capture("queued-options", [.. playlist, Key.Left]);
        await Capture("queued-end", [.. playlist, .. Enumerable.Repeat(Key.Down, 8)]);

        File.Delete(Path.Combine(Storage.Home, "queue.json"));

        string chart = Path.Combine(library, "song.txt");
        string solo = File.ReadAllText(chart);

        WriteParts(chart, "Mira", "Leo");
        await Capture("duet", Key.Enter, Key.Enter);
        await Capture("duet-track", Key.Enter, Key.Enter, Key.Down, Key.Down);
        await Capture("duet-quit", Key.Enter, Key.Enter, Key.Down, Key.Down, Key.Down);

        WriteParts(chart, "Mira", "Leo", "Sam", "Bea");
        await Capture("group", Key.Enter, Key.Enter);
        await Capture("group-track", Key.Enter, Key.Enter, Key.Down, Key.Right);
        WriteParts(chart, "Mira", "Leo", "Sam", "Sam", "Bea");
        await Capture("group-odd", Key.Enter, Key.Enter);
        await Capture("group-colors", Key.Enter, Key.Enter, Key.Down, Key.Right);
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

        for (int i = 0; i < singers.Length; i++)
            lines.Add($"#P{i + 1}:{singers[i]}");

        for (int i = 0; i < singers.Length; i++)
        {
            lines.Add($"P {i + 1}");
            lines.Add(": 0 16 3 Test");
        }

        lines.Add("E");
        File.WriteAllLines(chart, lines);
    }

    // Isolate overlays in the real window with the same templates and fonts.
    // The playback clock and guest URL are fixed for reproducible captures.
    static void CaptureOverlay(string path, MenuTheme theme, params Avalonia.Controls.Control[] layers)
    {
        using var host = DesktopHost.Create(new Settings { Theme = theme.Name, Port = 0 });
        var window = host.Services.GetRequiredService<MainWindow>();
        var scene = new Avalonia.Controls.Panel();

        scene.SetValue(ThemeText.PaletteProperty, theme);
        scene.Children.AddRange(layers);
        window.Content = scene;
        window.Show();

        using var captured = window.CaptureRenderedFrame() ?? throw new InvalidDataException(path);

        captured.Save(path, PngBitmapEncoderOptions.Default);
        window.Close();
    }

    static void CapturePause(string folder, string theme, string prefix, string chart)
    {
        var settings = new Settings { Theme = theme };
        using var palette = new MenuTheme(theme);
        using var canvas = new Canvas(settings);
        using var stage = new StageView(canvas, settings, Charts.Read(chart).Song);
        var menu = new PauseMenu(canSkip: true);

        var scene = canvas.CreateScene(() =>
        {
            stage.DrawBackground(42);
            stage.DrawClock(42, 120);
        });

        foreach (string name in new[] { "resume", "restart", "skip", "abort", "quit" })
        {
            var surface = new StageSurface { DataContext = scene };
            var popup = new PopupView { DataContext = menu.CreateView(palette, 768, null) };
            CaptureOverlay(Path.Combine(folder, $"{prefix}-pause-{name}.png"), palette, surface, popup);
            menu.Move(1);
        }
    }

    static void CaptureNotices(string folder, string theme, string prefix)
    {
        using var palette = new MenuTheme(theme);
        var lan = new GuestAddress("192.0.2.1:8000", "");
        var local = new GuestAddress("127.0.0.1:8000", "");

        Avalonia.Controls.Image Art(string name) => new()
        {
            Source = palette.Picture(name),
            Stretch = Avalonia.Media.Stretch.UniformToFill
        };

        void Draw(string name, GuestAddress address, bool home)
        {
            var notice = new NoticeView { DataContext = home ? NoticeViewModel.Create(palette, 768, address) : null };
            CaptureOverlay(Path.Combine(folder, $"{prefix}-{name}.png"), palette,
                Art("intro_bg.svg"), Art(home ? "intro_sing.svg" : "intro_configure.svg"), notice);
        }

        Draw("guest-qr", lan, home: true);
        Draw("guest-settings", lan, home: false);
        Draw("guest-local", local, home: true);
    }
}
