using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Karaokous;

/// <summary>
/// Projects the current screen into bindable menu state only when that state changes.
/// </summary>
internal sealed class MenuPresenter : ObservableObject, IDisposable
{
    readonly Desktop desktop;
    readonly Navigation screens;
    readonly Display display;
    readonly Playlist queue;
    readonly GuestServer guests;
    MenuActions? actions;
    bool scheduled;
    bool disposed;
    int pixelWidth;

    /// <summary>Completes when the images requested by the current menu have loaded.</summary>
    public Task ArtworkReady { get; private set; } = Task.CompletedTask;

    public Notifications Notifications { get; }

    /// <summary>Palette used by the animated menu background when the current screen needs it.</summary>
    public MenuTheme? BackgroundTheme { get; private set => SetProperty(ref field, value); }
    public MenuTheme Theme { get; private set => SetProperty(ref field, value); }
    public ScreenViewModel? Page { get; private set => SetProperty(ref field, value); }
    public PopupViewModel? PlaylistActions { get; private set => SetProperty(ref field, value); }
    public Bitmap? Logo { get; private set => SetProperty(ref field, value); }

    /// <summary>
    /// Available logical height used by menus after the width has been scaled to the window.
    /// </summary>
    public double Height { get; private set => SetProperty(ref field, value); }

    /// <summary>Subscribes to screen, theme and queue changes for the lifetime of the window.</summary>
    public MenuPresenter(Desktop desktop, Navigation screens, Display display, Playlist queue,
        GuestServer guests, Notifications notifications)
    {
        this.desktop = desktop;
        this.screens = screens;
        this.display = display;
        this.queue = queue;
        this.guests = guests;
        Notifications = notifications;
        Theme = new MenuTheme(display.Theme);

        desktop.SceneChanged += Invalidate;
        queue.Changed += OnQueueChanged;
    }

    /// <summary>Marshals guest edits back to the UI thread before refreshing the visible queue.</summary>
    void OnQueueChanged()
    {
        // A phone can update the queue on a server thread while holding its lock.
        Dispatcher.UIThread.Post(() =>
        {
            if (screens.Current is PlaylistViewModel or BrowserViewModel)
                Invalidate();
        });
    }

    /// <summary>Refreshes menu layout and artwork when either viewport dimension changes.</summary>
    /// <param name="height">Available height in theme coordinates.</param>
    /// <param name="width">Window width in physical pixels for sizing song pictures.</param>
    public void Resize(double height, int width)
    {
        if (Height == height && pixelWidth == width)
            return;

        pixelWidth = width;
        Height = height;
        Invalidate();
    }

    /// <summary>Combines pending UI changes into a single refresh on the dispatcher.</summary>
    void Invalidate()
    {
        // Retire buttons immediately. Coalesce all changes during one input
        // event into a single binding update before Avalonia lays out the view.
        actions?.Retire();

        if (scheduled || disposed || Height <= 0)
            return;

        scheduled = true;
        Dispatcher.UIThread.Post(Refresh, DispatcherPriority.Render);
    }

    /// <summary>
    /// Retires old commands and updates the current view model against the active theme.
    /// </summary>
    async void Refresh()
    {
        scheduled = false;

        if (disposed)
            return;

        var current = actions = new MenuActions(desktop);
        Show(screens.Current, current);

        var artwork = Theme.Songs.LoadVisibleAsync();
        ArtworkReady = artwork ?? Task.CompletedTask;

        if (artwork == null)
            return;

        await artwork;

        if (actions == current)
            Invalidate();
    }

    /// <summary>Binds the active screen and any playlist popup to the window's data templates.</summary>
    /// <param name="screen">Screen to bind to the window.</param>
    /// <param name="buttons">Commands scoped to this presentation of the screen.</param>
    void Show(Screen screen, MenuActions buttons)
    {
        if (Theme.Name != display.Theme)
        {
            Theme.Dispose();
            Theme = new MenuTheme(display.Theme);
        }

        Theme.Songs.BeginFrame(pixelWidth);

        // Refresh the existing view model. Settings may return one of its
        // pickers, and jukebox playback uses the stage without a menu.
        Page = screen switch
        {
            HomeViewModel home => home.RefreshView(Theme, buttons, Height, desktop.LibraryLoaded, guests.Address),
            SettingsViewModel settings => settings.RefreshView(Theme, buttons, Height),
            BrowserViewModel { Jukebox: true } => null,
            BrowserViewModel browser => browser.RefreshView(Theme, buttons, Height, screens.ChooseSong),
            PlaylistViewModel playlist => playlist.RefreshView(Theme, buttons, Height),
            SingingViewModel live => live.RefreshView(Theme, buttons, Height, screens.ChoosePauseAction),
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

        Logo = Page is null or SingingViewModel or VocalSelectionViewModel ? null : Theme.Picture("logo.svg");

        BackgroundTheme = Page is HomeViewModel or SettingsViewModel ? Theme : null;
    }

    public void Dispose()
    {
        disposed = true;
        desktop.SceneChanged -= Invalidate;
        queue.Changed -= OnQueueChanged;
        actions?.Retire();
        Theme.Dispose();
    }
}
