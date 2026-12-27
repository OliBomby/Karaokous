using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Karaokous;

// Only the video and karaoke stage need continuous pixel uploads. Menu
// controls are siblings in the visual tree and never enter this bitmap.
internal sealed class StageSurface : Image
{
    WriteableBitmap? bitmap;
    Desktop? desktop;
    Window? window;
    bool scheduled;
    bool animating;

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);

        // Fixed stills (such as a captured pause menu) only use Present.
        if (DataContext is not Desktop source || TopLevel.GetTopLevel(this) is not Window host) return;

        desktop = source;
        desktop.SceneChanged += Schedule;
        window = host;
        window.PropertyChanged += WindowChanged;
        window.ScalingChanged += ScalingChanged;
        PresentStage();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        if (desktop != null) desktop.SceneChanged -= Schedule;
        if (window != null)
        {
            window.PropertyChanged -= WindowChanged;
            window.ScalingChanged -= ScalingChanged;
        }
        desktop = null;
        window = null;
        base.OnUnloaded(e);
    }

    void ScalingChanged(object? sender, EventArgs e) => Schedule();

    void WindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TopLevel.ClientSizeProperty || e.Property == Window.WindowStateProperty)
            Schedule();
    }

    // Several events can describe one transition (stop preview, open song,
    // start audio). Draw only the resulting scene, once input has finished.
    void Schedule()
    {
        if (scheduled) return;
        scheduled = true;
        Dispatcher.UIThread.Post(PresentStage, DispatcherPriority.Render);
    }

    void PresentStage()
    {
        scheduled = false;
        if (desktop == null || window == null || window.WindowState == WindowState.Minimized) return;
        var size = PixelSize.FromSize(window.ClientSize, window.RenderScaling);
        if (size.Width <= 0 || size.Height <= 0) return;

        if (desktop.RenderStage(size.Width, size.Height) is not { } canvas)
        {
            if (bitmap != null) Release();
            return;
        }

        Present(canvas.Frame);
        if (animating || !canvas.NeedsAnotherFrame) return;

        animating = true;
        window.RequestAnimationFrame(NextFrame);
    }

    void NextFrame(TimeSpan time)
    {
        animating = false;
        if (!scheduled && bitmap != null) PresentStage();
    }

    public void Present(FrameBuffer frame)
    {
        var size = new PixelSize(frame.Width, frame.Height);
        if (bitmap?.PixelSize != size)
        {
            Release();
            bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            Source = bitmap;
        }

        using (var buffer = bitmap.Lock())
            frame.CopyTo(buffer.Address, buffer.RowBytes);
        InvalidateVisual();
    }

    public void Release()
    {
        Source = null;
        bitmap?.Dispose();
        bitmap = null;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Release();
        base.OnDetachedFromVisualTree(e);
    }
}
