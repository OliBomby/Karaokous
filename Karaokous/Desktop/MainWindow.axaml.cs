using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Karaokous;

/// <summary>
/// Bridges native window events, keyboard input, file drops and screenshot requests to the
/// desktop.
/// </summary>
internal sealed partial class MainWindow : Window
{
    readonly Desktop desktop;
    readonly Display display;
    readonly MenuPresenter menus;
    readonly Notifications notifications;
    int monitor = -1;
    SongRepeat? repeat;
    bool escapeHeld;

    /// <summary>Connects the host services to the window and its input and display events.</summary>
    /// <param name="desktop">Input and screen coordinator.</param>
    /// <param name="display">Owner of the stage canvas and display settings.</param>
    /// <param name="notifications">Desktop status and error messages.</param>
    /// <param name="menus">Presenter that binds the active screen to the window.</param>
    public MainWindow(Desktop desktop, Display display, Notifications notifications, MenuPresenter menus)
    {
        InitializeComponent();
        this.menus = menus;
        DataContext = menus;
        Stage.DataContext = desktop;
        this.desktop = desktop;
        this.display = display;
        this.notifications = notifications;

        DragDrop.AddDropHandler(this, DropFiles);
        DragDrop.AddDragOverHandler(this, DragOver);
        desktop.ScreenshotRequested += RequestScreenshot;
        Deactivated += (_, _) =>
        {
            repeat = null;
            escapeHeld = false;
        };
        SizeChanged += OnSizeChanged;
        ScalingChanged += OnScalingChanged;
        display.Changed += ApplyDisplay;
        Screens.Changed += ScreensChanged;
        ApplyDisplay();
    }

    void ScreensChanged(object? sender, EventArgs e) => ApplyDisplay();

    /// <summary>Places the window on the requested monitor and applies the fullscreen setting.</summary>
    void ApplyDisplay()
    {
        display.MonitorCount = Math.Max(1, Screens.ScreenCount);

        int index = Math.Clamp(display.Monitor, 0, display.MonitorCount - 1);

        if (monitor != index && Screens.All.Count > 0)
        {
            WindowState = WindowState.Normal;

            var screen = Screens.All[index];
            var size = PixelSize.FromSize(new Size(Width, Height), screen.Scaling);
            Position = screen.WorkingArea.CenterRect(new PixelRect(default, size)).Position;
            monitor = index;
        }

        WindowState = display.Fullscreen ? WindowState.FullScreen : WindowState.Normal;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Scene.Focus();
        ResizeScene();
    }

    void OnSizeChanged(object? sender, SizeChangedEventArgs e) => ResizeScene();
    void OnScalingChanged(object? sender, EventArgs e) => ResizeScene();

    /// <summary>Updates the menu and stage dimensions after a size or scale change.</summary>
    void ResizeScene()
    {
        var size = PixelSize.FromSize(ClientSize, RenderScaling);

        if (!IsVisible || size.Width <= 0 || size.Height <= 0)
            return;

        menus.Resize(Canvas.Width * (double)size.Height / size.Width, size.Width);
    }

    // Let pending bindings reach the visual tree before capturing it.
    void RequestScreenshot() => Dispatcher.UIThread.Post(SaveScreenshot, DispatcherPriority.Loaded);

    /// <summary>Renders the window and stage together at the current display scale.</summary>
    internal void Capture(RenderTargetBitmap image)
    {
        Scene.UpdateLayout();
        Stage.Capture(image, Scene);
    }

    /// <summary>Writes the captured image to the profile and reports its location.</summary>
    void SaveScreenshot()
    {
        if (!IsVisible)
            return;

        var size = PixelSize.FromSize(ClientSize, RenderScaling);

        try
        {
            string path = Path.Combine(Storage.Home, $"karaokous-{DateTime.Now:yyyyMMdd-HHmmssfff}.png");
            double dpi = 96 * RenderScaling;
            using var image = new RenderTargetBitmap(size, new Vector(dpi, dpi));

            Capture(image);
            image.Save(path, PngBitmapEncoderOptions.Default);
            notifications.Flash(path);
        }
        catch (Exception error)
        {
            notifications.Report(error);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);

        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed && desktop.Current is not HomeViewModel)
        {
            desktop.Back();
            e.Handled = true;
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);

        if (e.Delta.Y == 0 || desktop.Current is SingingViewModel { Pause: null })
            return;

        desktop.Scroll(e.Delta.Y > 0 ? -1 : 1, menus.Height);
        e.Handled = true;
    }

    /// <summary>Routes key presses to the desktop and tracks held shortcuts.</summary>
    /// <param name="e">Key event and modifier state.</param>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Handled)
            return;

        // Holding Escape while backing out of another screen must never
        // select or activate Quit on the home screen.
        if (e.Key == Key.Escape)
        {
            if (escapeHeld && desktop.Current is HomeViewModel)
            {
                e.Handled = true;
                return;
            }
            escapeHeld = true;
        }

        if (e.Key is Key.Left or Key.Right && BrowsingSongs)
        {
            e.Handled = true;
            if (repeat?.Key == e.Key)
                return;

            // The press moves immediately. Ignore native repeats from here to key-up.
            repeat = new SongRepeat(e.Key);
            RepeatArrow(repeat);
        }

        double height = Canvas.Width * ClientSize.Height / Math.Max(1, ClientSize.Width);

        desktop.KeyDown(e.Key, e.KeyModifiers, height);

        // Avalonia generates TextInput only for unhandled keys. Consume
        // shortcuts and navigation, leaving printable text to the IME.
        e.Handled |= (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0
            || e.Key is Key.Enter or Key.Tab or Key.Escape or Key.Back;
    }

    bool BrowsingSongs => desktop.Current is BrowserViewModel
    { Jukebox: false, Popup: null, Picker.Focus: SongBrowser.Row.Songs };

    void RepeatArrow(SongRepeat held) => RequestAnimationFrame(_ =>
    {
        if (repeat != held)
            return;

        if (!BrowsingSongs)
        {
            repeat = null;
            return;
        }

        if (held.Due())
            desktop.KeyDown(held.Key, KeyModifiers.None, menus.Height);

        RepeatArrow(held);
    });

    /// <summary>Releases the held key so the next press is a new interaction.</summary>
    /// <param name="e">Released key and modifier state.</param>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            escapeHeld = false;
        if (repeat?.Key == e.Key)
            repeat = null;

        base.OnKeyUp(e);
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);

        if (e.Handled || string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl))
            return;

        desktop.Type(e.Text);
        e.Handled = true;
    }

    /// <summary>Advertises whether the window can accept the dragged files.</summary>
    static void DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Sends local paths from a drop to the song library.</summary>
    void DropFiles(object? sender, DragEventArgs e)
    {
        try
        {
            var files = e.DataTransfer.TryGetFiles();

            if (files != null)
                desktop.AddFolders(files.Select(file => file.TryGetLocalPath()).OfType<string>());
        }
        catch (Exception error)
        {
            notifications.Report(error);
        }

        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        repeat = null;
        desktop.ScreenshotRequested -= RequestScreenshot;
        SizeChanged -= OnSizeChanged;
        ScalingChanged -= OnScalingChanged;
        display.Changed -= ApplyDisplay;
        Screens.Changed -= ScreensChanged;
        base.OnClosed(e);
    }
}
