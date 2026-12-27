using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Windows.Input;

namespace Karaokous;

// A button targets the screen that created it. If an idle timeout switches
// songs between pointer down and up, ignore the old button.
internal sealed class MenuActions(Desktop desktop, Navigation screens, double height)
{
    readonly long revision = desktop.Revision;
    readonly object screen = desktop.Current;

    public ICommand Run(Action action) => new RelayCommand(() =>
    {
        if (desktop.Current == screen && desktop.Revision == revision)
            desktop.Interact(action);
    });

    public ICommand Activate(Action? select = null, Key key = Key.Enter) => Run(() =>
    {
        select?.Invoke();
        screens.HandleKey(key, ctrl: false, shift: false, height);
    });
}

internal sealed class MenuPresenter(Desktop desktop, Display display, Navigation screens,
    Playlist queue, GuestServer guests, Notifications notifications) : ObservableObject, IDisposable
{
    public object? Page { get; set => SetProperty(ref field, value); }
    public PopupModel? Popup { get; set => SetProperty(ref field, value); }
    public NoticeModel? Notice { get; set => SetProperty(ref field, value); }
    public Bitmap? Logo { get; set => SetProperty(ref field, value); }
    public string? Message { get; set => SetProperty(ref field, value); }
    public double Height { get; set => SetProperty(ref field, value); }
    public Bitmap? Background { get; set => SetProperty(ref field, value); }
    public Bitmap? Tint { get; set => SetProperty(ref field, value); }
    public double Blend { get; set => SetProperty(ref field, value); }

    public MenuTheme Theme { get; private set; } = new(display.Theme);
    MenuBackground? backdrop;
    MenuState state;
    readonly OptionAnimation animation = new();

    // Compare cheap state on each tick. Rebuild a menu only after input,
    // a library update, a phone edit or a change to the window or media.
    readonly record struct MenuState(object Screen, long Input, long Queue, bool Loaded,
        GuestAddress? Address, double Height, bool Video, Song? Song, bool Jukebox);

    public void Update(double height)
    {
        if (Theme.Name != display.Theme)
        {
            DisposeTheme();
            Theme = new MenuTheme(display.Theme);
            state = default;
        }

        double now = screens.Now;
        object screen = desktop.Current is SettingsScreen settings ? settings.Current : desktop.Current;
        var browser = screen as BrowserScreen;
        long requests = screen is BrowserScreen or PlaylistMenu ? queue.Revision : 0;
        var next = new MenuState(screen, desktop.Revision, requests, desktop.Loaded,
            guests.Address, height, browser?.ShowVideo == true, browser?.Selected, browser?.Jukebox == true);

        Message = notifications.ActiveMessage;
        if (state != next)
        {
            Height = height;
            Show(next);
            state = next;
        }

        if (screen is HomeMenu or ConfigurationMenu)
        {
            if (backdrop == null && Theme.Load("intro_bg.svg") is { } art)
                backdrop = new MenuBackground(art);
            if (backdrop != null) (Background, Tint, Blend) = backdrop.Update((long)(now * 1000));
        }

        if (Page is OptionsPage options) animation.Tick(options, now);
    }

    void Show(MenuState next)
    {
        var actions = new MenuActions(desktop, screens, Height);
        var screen = next.Screen;
        bool intro = screen is HomeMenu or ConfigurationMenu;
        if (!intro) Background = Tint = null;
        if (screen is not ConfigurationMenu) animation.Reset();

        Logo = next.Jukebox || screen is VocalMenu or PerformanceScreen ? null : Theme.Picture("logo.svg");
        if (!intro || next.Address == null) Notice = null;
        else if (state.Address != next.Address || state.Height != Height || state.Screen != screen)
            Notice = NoticeModel.Create(Theme, Height, next.Address, screen is HomeMenu);

        Page = screen switch
        {
            HomeMenu home => new HomePage(home, actions, Theme, Height, next.Loaded),
            ConfigurationMenu options => new OptionsPage(options, actions, Theme, Height),
            FolderPicker folders => new FolderPage(folders, actions, Theme, Height),
            AudioDevices devices => new DevicePage(devices, actions, Theme, Height),
            PlaylistMenu playlist => new QueuePage(playlist, actions, Theme, Height),
            BrowserScreen browser when !next.Jukebox => new BrowserPage(browser, actions, Theme, Height, queue),
            _ => null
        };

        Popup = screen switch
        {
            BrowserScreen { Popup: { } popup } => PopupModel.Playlist(Theme, Height, popup, actions, false),
            PlaylistMenu { Popup: { } popup } => PopupModel.Playlist(Theme, Height, popup, actions,
                Page is QueuePage { Full: true }),
            PerformanceScreen { Pause: { } pause } => PopupModel.Pause(Theme, Height, pause, actions),
            VocalMenu vocals => PopupModel.Vocals(Theme, Height, vocals, actions),
            _ => null
        };
    }

    void DisposeTheme()
    {
        backdrop?.Dispose();
        backdrop = null;
        Theme.Dispose();
    }

    public void Dispose() => DisposeTheme();
}
