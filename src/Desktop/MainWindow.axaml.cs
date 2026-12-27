using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;

namespace Karaokous;

internal sealed partial class MainWindow : Window
{
    readonly Desktop desktop;
    readonly Display display;
    readonly Notifications notifications;
    WriteableBitmap? bitmap;
    int monitor = -1;

    public MainWindow(Desktop desktop, Display display, Notifications notifications)
    {
        InitializeComponent();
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
        Stage.Focus();
        RequestAnimationFrame(NextFrame);
    }

    // Work in physical pixels so scaling across monitors never adds a second
    // filter to the lyrics. The same bitmap serves every frame at this size.
    void NextFrame(TimeSpan time)
    {
        if (!IsVisible) return;
        if (desktop.Closing)
        {
            Close();
            return;
        }

        desktop.Update();
        var size = PixelSize.FromSize(ClientSize, RenderScaling);
        if (size.Width > 0 && size.Height > 0 && WindowState != WindowState.Minimized)
        {
            var frame = desktop.Draw(size.Width, size.Height);
            if (bitmap?.PixelSize != size)
            {
                bitmap?.Dispose();
                bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                Stage.Source = bitmap;
            }

            using (var buffer = bitmap.Lock())
                frame.CopyTo(buffer.Address, buffer.RowBytes);
            Stage.InvalidateVisual();
        }

        RequestAnimationFrame(NextFrame);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;

        double height = Canvas.Width * ClientSize.Height / Math.Max(1, ClientSize.Width);
        try { desktop.KeyDown(e.Key, e.KeyModifiers, height); }
        catch (Exception error) { notifications.Report(error); }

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
        bitmap?.Dispose();
        base.OnClosed(e);
    }
}
