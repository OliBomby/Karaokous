using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Karaokous;

internal sealed class MenuPresenter : ObservableObject, IDisposable
{
    readonly Desktop desktop;
    readonly Navigation screens;
    readonly Display display;
    readonly Playlist queue;
    readonly GuestServer guests;
    readonly Notifications notifications;
    readonly BrowserPlayback previews;
    readonly SettingsAnimation settingsAnimation = new();
    readonly BrowserAnimation carousel = new();
    MenuBackground? backdrop;
    MenuActions? actions;

    public MenuTheme Theme { get; private set; }
    public ScreenViewModel? Page { get; private set => SetProperty(ref field, value); }
    public PopupViewModel? PlaylistActions { get; private set => SetProperty(ref field, value); }
    public Bitmap? Logo { get; private set => SetProperty(ref field, value); }
    public string? Message { get; private set => SetProperty(ref field, value); }
    public double Height { get; private set => SetProperty(ref field, value); }
    public Bitmap? Background { get; private set => SetProperty(ref field, value); }
    public Bitmap? Tint { get; private set => SetProperty(ref field, value); }
    public double Blend { get; private set => SetProperty(ref field, value); }

    public MenuPresenter(Desktop desktop, Navigation screens, Display display, Playlist queue,
        GuestServer guests, Notifications notifications, BrowserPlayback previews)
    {
        this.desktop = desktop;
        this.screens = screens;
        this.display = display;
        this.queue = queue;
        this.guests = guests;
        this.notifications = notifications;
        this.previews = previews;
        Theme = new MenuTheme(display.Theme);

        desktop.MenuChanged += Invalidate;
        screens.ScreenChanged += Invalidate;
        previews.PlayerChanged += Invalidate;
        queue.Changed += OnQueueChanged;
    }

    void OnQueueChanged()
    {
        // A phone can update the queue on a server thread while holding its lock.
        Dispatcher.UIThread.Post(() =>
        {
            if (screens.Current is PlaylistViewModel or BrowserViewModel) Invalidate();
        });
    }

    void Invalidate()
    {
        actions?.Retire();
        actions = null;
    }

    public void Update(double height)
    {
        // Changes during one action (e.g. stop preview, start song, remove
        // request) produce a single view once the action has finished.
        if (Height != height)
        {
            Height = height;
            Invalidate();
        }

        if (actions == null)
        {
            actions = new MenuActions(desktop);
            Show(screens.Current, actions);
        }

        Message = notifications.ActiveMessage;
        double now = screens.Now;
        if (Page is HomeViewModel or SettingsViewModel && backdrop != null)
            (Background, Tint, Blend) = backdrop.Update((long)(now * 1000));
        if (Page is SettingsViewModel options) settingsAnimation.Tick(options, now);
        if (Page is BrowserViewModel browser) carousel.Tick(browser, Height, now, screens.IdleSeconds);
    }

    void Show(Screen screen, MenuActions buttons)
    {
        if (Theme.Name != display.Theme)
        {
            DisposeTheme();
            Theme = new MenuTheme(display.Theme);
        }

        // Refresh the existing view model. Settings may return one of its
        // pickers, and jukebox playback uses the stage without a menu.
        Page = screen switch
        {
            HomeViewModel home => home.RefreshView(Theme, buttons, Height, desktop.Loaded, guests.Address),
            SettingsViewModel settings => settings.RefreshView(Theme, buttons, Height),
            BrowserViewModel { Jukebox: true } => null,
            BrowserViewModel browser => browser.RefreshView(Theme, buttons, Height, screens.ChooseSong),
            PlaylistViewModel playlist => playlist.RefreshView(Theme, buttons, Height),
            PerformanceViewModel live => live.RefreshView(Theme, buttons, Height, screens.ChoosePauseAction),
            VocalSelectionViewModel vocals => vocals.RefreshView(Theme, buttons, Height, screens.ChooseVocalPart)
        };

        // Playlist actions are shared by the browser and the queue. They
        // appear above the logo, whichever screen opened them.
        PlaylistActions = Page switch
        {
            BrowserViewModel { Popup: { } popup } => popup.CreateView(Theme, Height,
                buttons.Choose(screens.ChooseBrowserAction), full: false),
            PlaylistViewModel { Popup: { } popup } playlist => popup.CreateView(Theme, Height,
                buttons.Choose(screens.ChoosePlaylistAction), playlist.Full),
            _ => null
        };

        Logo = Page is null or PerformanceViewModel or VocalSelectionViewModel ? null : Theme.Picture("logo.svg");

        if (Page is not SettingsViewModel) settingsAnimation.Reset();
        if (Page is not BrowserViewModel) carousel.Reset();
        if (Page is HomeViewModel or SettingsViewModel)
        {
            if (backdrop == null && Theme.Load("intro_bg.svg") is { } art)
                backdrop = new MenuBackground(art);
        }
        else Background = Tint = null;
    }

    void DisposeTheme()
    {
        backdrop?.Dispose();
        backdrop = null;
        Theme.Dispose();
    }

    public void Dispose()
    {
        desktop.MenuChanged -= Invalidate;
        screens.ScreenChanged -= Invalidate;
        previews.PlayerChanged -= Invalidate;
        queue.Changed -= OnQueueChanged;
        Invalidate();
        DisposeTheme();
    }
}
