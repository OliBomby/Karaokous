using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace Karaokous;

internal sealed partial class MainWindow : Window
{
    readonly Desktop desktop;
    readonly Display display;
    readonly MenuPresenter menus;
    readonly Notifications notifications;
    int monitor = -1;

    public MainWindow(Desktop desktop, Display display, Notifications notifications, MenuPresenter menus)
    {
        InitializeComponent();
        this.menus = menus;
        DataContext = menus;
        this.desktop = desktop;
        this.display = display;
        this.notifications = notifications;

        DragDrop.AddDropHandler(this, DropFiles);
        DragDrop.AddDragOverHandler(this, DragOver);
        display.Changed += ApplyDisplay;
        Screens.Changed += ScreensChanged;
        ApplyDisplay();
    }

    void ScreensChanged(object? sender, EventArgs e) => ApplyDisplay();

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
    }

    public void RenderFrame()
    {
        if (!IsVisible) return;
        if (desktop.Closing)
        {
            Close();
            return;
        }

        desktop.Update();
        var size = PixelSize.FromSize(ClientSize, RenderScaling);
        if (size.Width <= 0 || size.Height <= 0 || WindowState == WindowState.Minimized) return;

        if (desktop.RenderStage(size.Width, size.Height) is { } frame) Stage.Present(frame);
        else if (Stage.Source != null) Stage.Release();

        var previous = menus.Page;
        menus.Update(Canvas.Width * (double)size.Height / size.Width);
        if (Scene.GetValue(ThemeText.PaletteProperty) != menus.Theme)
            Scene.SetValue(ThemeText.PaletteProperty, menus.Theme);

        if (previous != menus.Page)
        {
            PageHost.UpdateChild();
            if (PageHost.Child is BrowserView browser) browser.Focus();
            else Scene.Focus();
        }

        if (desktop.ScreenshotRequested) SaveScreenshot(size);
    }

    void SaveScreenshot(PixelSize size)
    {
        desktop.ScreenshotRequested = false;
        try
        {
            string path = Path.Combine(Storage.Home, $"karaokous-{DateTime.Now:yyyyMMdd-HHmmssfff}.png");
            double dpi = 96 * RenderScaling;
            using var image = new RenderTargetBitmap(size, new Vector(dpi, dpi));
            Scene.UpdateLayout();
            image.Render(Scene);
            image.Save(path, PngBitmapEncoderOptions.Default);
            notifications.Flash(path);
        }
        catch (Exception error) { notifications.Report(error); }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed && desktop.Current is not HomeMenu)
        {
            Navigate(Key.Escape);
            e.Handled = true;
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.Delta.Y == 0 || desktop.Current is PerformanceScreen { Pause: null }) return;
        bool songs = desktop.Current is BrowserScreen { Popup: null, Jukebox: false };
        Key up = songs ? Key.Left : Key.Up;
        Key down = songs ? Key.Right : Key.Down;
        Navigate(e.Delta.Y > 0 ? up : down);
        e.Handled = true;
    }

    void Navigate(Key key, KeyModifiers modifiers = default)
    {
        double height = Canvas.Width * ClientSize.Height / Math.Max(1, ClientSize.Width);
        try { desktop.KeyDown(key, modifiers, height); }
        catch (Exception error) { notifications.Report(error); }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        Navigate(e.Key, e.KeyModifiers);

        // Avalonia generates TextInput only for unhandled keys. Consume
        // shortcuts and navigation, leaving printable text to the IME.
        e.Handled = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0
            || e.Key is Key.Enter or Key.Tab or Key.Escape or Key.Back;
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl)) return;
        try { desktop.Type(e.Text); }
        catch (Exception error) { notifications.Report(error); }
        e.Handled = true;
    }

    static void DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void DropFiles(object? sender, DragEventArgs e)
    {
        try
        {
            var files = e.DataTransfer.TryGetFiles();
            if (files != null) desktop.AddFolders(files.Select(file => file.TryGetLocalPath()).OfType<string>());
        }
        catch (Exception error) { notifications.Report(error); }
        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        display.Changed -= ApplyDisplay;
        Screens.Changed -= ScreensChanged;
        base.OnClosed(e);
    }
}
