using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Karaokous;

internal abstract class MenuPage : ObservableObject
{
    public Bitmap? Background { get; protected init; }
}

internal sealed class MenuPresenter : ObservableObject, IDisposable
{
    readonly Desktop desktop;
    readonly Navigation screens;
    readonly Display display;
    readonly Playlist queue;
    readonly GuestServer guests;
    readonly Notifications notifications;
    readonly BrowserPlayback previews;
    readonly OptionAnimation animation = new();
    readonly BrowserAnimation carousel = new();
    MenuBackground? backdrop;
    MenuActions? actions;

    public MenuTheme Theme { get; private set; }
    public MenuPage? Page { get; private set => SetProperty(ref field, value); }
    public PopupModel? Popup { get; private set => SetProperty(ref field, value); }
    public NoticeModel? Notice { get; private set => SetProperty(ref field, value); }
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
            if (screens.Current is PlaylistMenu or BrowserScreen) Invalidate();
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
        if (Page is HomePage or OptionsPage && backdrop != null)
            (Background, Tint, Blend) = backdrop.Update((long)(now * 1000));
        if (Page is OptionsPage options) animation.Tick(options, now);
        if (Page is BrowserPage browser) carousel.Tick(browser, Height, now, screens.IdleSeconds);
    }

    void Show(Screen screen, MenuActions buttons)
    {
        if (Theme.Name != display.Theme)
        {
            DisposeTheme();
            Theme = new MenuTheme(display.Theme);
        }

        Page = screen switch
        {
            HomeMenu home => new HomePage(home, buttons, Theme, Height, desktop.Loaded),
            SettingsScreen settings => SettingsPageFor(settings, buttons),
            BrowserScreen { Jukebox: true } => null,
            BrowserScreen browser => new BrowserPage(browser, buttons, Theme, Height, queue, screens.ChooseSong),
            PlaylistMenu playlist => new QueuePage(playlist, buttons, Theme, Height),
            PerformanceScreen or VocalMenu => null
        };

        Popup = screen switch
        {
            BrowserScreen { Popup: { } popup } => PopupModel.Playlist(Theme, Height, popup,
                buttons.Choose(screens.ChooseBrowserAction), false),
            PlaylistMenu { Popup: { } popup } => PopupModel.Playlist(Theme, Height, popup,
                buttons.Choose(screens.ChoosePlaylistAction), Page is QueuePage { Full: true }),
            PerformanceScreen { Pause: { } pause } => PopupModel.Pause(Theme, Height, pause,
                buttons.Choose(screens.ChoosePauseAction)),
            VocalMenu vocals => PopupModel.Vocals(Theme, Height, vocals, buttons.Choose(screens.ChooseVocalPart)),
            _ => null
        };

        Logo = Page == null ? null : Theme.Picture("logo.svg");
        if (Page is not OptionsPage) animation.Reset();
        if (Page is not BrowserPage) carousel.Reset();
        if (Page is HomePage or OptionsPage)
        {
            if (backdrop == null && Theme.Load("intro_bg.svg") is { } art)
                backdrop = new MenuBackground(art);
            Notice = Page is HomePage && guests.Address is { } address
                ? NoticeModel.Create(Theme, Height, address) : null;
        }
        else
        {
            Background = Tint = null;
            Notice = null;
        }
    }

    MenuPage SettingsPageFor(SettingsScreen settings, MenuActions buttons) => settings.Current switch
    {
        ConfigurationMenu options => new OptionsPage(options, buttons, Theme, Height),
        FolderPicker folders => new FolderPage(folders, buttons, Theme, Height),
        AudioDevices devices => new DevicePage(devices, buttons, Theme, Height, settings.UseDevice)
    };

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
