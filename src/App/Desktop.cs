using Microsoft.Extensions.Hosting;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Karaokous;

// The entry thread owns SDL. Each frame applies completed work, processes
// input, updates the current screen and presents one image.
internal sealed class Desktop(Settings settings, DesktopWindow window, Navigation screens,
    BrowserScreen browser, BackgroundJobs jobs, GuestServer guests, Notifications notifications,
    IHostApplicationLifetime lifetime) : IDisposable
{
    bool running = true;
    bool loaded;
    bool screenshot;

    public void Run(bool openBrowser, string? play)
    {
        jobs.LibraryChanged += browser.Refresh;
        if (openBrowser) screens.Browse();

        const double frameInterval = 1d / 60;
        while (running && !screens.Quit && !lifetime.ApplicationStopping.IsCancellationRequested && !guests.Stopping)
        {
            long frameStart = Stopwatch.GetTimestamp();
            if (!loaded && jobs.InitialLoad.IsCompleted) FinishLoading(play);

            jobs.Update();
            ReadInput();
            if (loaded) screens.Update();
            DrawFrame();

            double delay = frameInterval - Stopwatch.GetElapsedTime(frameStart).TotalSeconds;
            if (delay > 0) Thread.Sleep(TimeSpan.FromSeconds(delay));
        }
    }

    void FinishLoading(string? play)
    {
        jobs.InitialLoad.GetAwaiter().GetResult();
        loaded = true;
        jobs.Analyze();
        browser.Refresh();
        guests.Restart();
        if (play != null) screens.Choose(play);
    }

    void ReadInput()
    {
        while (SDL_PollEvent(out var e) == 1)
        {
            try { Input(e); }
            catch (Exception error) { notifications.Report(error); }
        }
    }

    void DrawFrame()
    {
        try
        {
            var canvas = window.Canvas;
            canvas.Begin();
            screens.Draw(canvas, loaded);
            notifications.Draw(canvas);
            if (screenshot) SaveScreenshot();
            canvas.Present();
        }
        catch (Exception error) when (screens.HasActiveMedia)
        {
            notifications.Report(error);
            screens.Browse();
        }
    }

    void SaveScreenshot()
    {
        screenshot = false;
        string path = Path.Combine(Storage.Home, $"karaokous-{DateTime.Now:yyyyMMdd-HHmmssfff}.png");
        window.Canvas.Screenshot(path);
        notifications.Flash(path);
    }

    // SDL owns the dropped path. Its C# package omits this deallocator.
    [DllImport("SDL2")]
    static extern void SDL_free(nint pointer);

    const SDL_Keymod Shortcut = SDL_Keymod.KMOD_CTRL | SDL_Keymod.KMOD_GUI;

    unsafe void Input(SDL_Event e)
    {
        switch (e.type)
        {
            case SDL_EventType.SDL_QUIT:
                running = false;
                break;
            case SDL_EventType.SDL_DROPFILE:
                AddDroppedFolder(e.drop.file);
                break;
            case SDL_EventType.SDL_TEXTINPUT:
                if ((SDL_GetModState() & Shortcut) != 0) return;
                screens.Type(Marshal.PtrToStringUTF8((nint)e.text.text));
                break;
            case SDL_EventType.SDL_KEYDOWN when loaded:
                screens.ResetIdleTime();
                var key = e.key.keysym.sym;
                KeyDown(key == SDLK_KP_ENTER ? SDLK_RETURN : key, e.key.keysym.mod);
                break;
        }
    }

    void AddDroppedFolder(nint pointer)
    {
        var path = Marshal.PtrToStringUTF8(pointer);
        SDL_free(pointer);
        if (path == null) return;

        var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path)!;
        settings.Folders = settings.Folders.Append(folder).Distinct().ToArray();
        settings.Save();
        jobs.Scan();
    }

    void KeyDown(SDL_Keycode key, SDL_Keymod modifiers)
    {
        bool ctrl = (modifiers & Shortcut) != 0;
        bool shift = (modifiers & SDL_Keymod.KMOD_SHIFT) != 0;
        bool alt = (modifiers & SDL_Keymod.KMOD_ALT) != 0;

        if (key == SDLK_F11 || (alt && key == SDLK_RETURN))
            window.SetFullscreen(!settings.Fullscreen);
        else if (key == SDLK_PRINTSCREEN || (ctrl && key == SDLK_F12))
            screenshot = true;
        else if (key == SDLK_PAUSE || (ctrl && key == SDLK_p))
            screens.TogglePause();
        else if (ctrl && (key is SDLK_UP or SDLK_DOWN) && !screens.InQueue)
        {
            int change = key == SDLK_UP ? 5 : -5;
            settings.Volume = Math.Clamp(settings.Volume + change, 0, 100);
            notifications.Flash($"Volume {settings.Volume}%");
        }
        else screens.HandleKey(key, ctrl, shift, window.Canvas.Measure().Height);
    }

    public void Dispose()
    {
        jobs.LibraryChanged -= browser.Refresh;
        settings.Save();
    }
}
