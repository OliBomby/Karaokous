using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace Karaokous;

/// <summary>
/// Connects the UI's scene changes to a custom visual that renders independently of the
/// dispatcher.
/// </summary>
internal sealed class StageSurface : Control
{
    Desktop? desktop;
    Window? window;
    CompositionCustomVisual? visual;
    StageFrame? frame;
    bool scheduled;
    bool capturing;

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        window = (Window)TopLevel.GetTopLevel(this)!;
        window.PropertyChanged += WindowChanged;
        window.ScalingChanged += ScalingChanged;
        desktop = DataContext as Desktop;

        if (desktop != null)
            desktop.SceneChanged += Schedule;

        var compositor = ElementComposition.GetElementVisual(this)!.Compositor;
        visual = compositor.CreateCustomVisual(new StageRenderer(ReportError));
        ElementComposition.SetElementChildVisual(this, visual);
        PresentStage();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        if (desktop != null)
            desktop.SceneChanged -= Schedule;

        if (window != null)
        {
            window.PropertyChanged -= WindowChanged;
            window.ScalingChanged -= ScalingChanged;
        }

        ElementComposition.SetElementChildVisual(this, null);
        visual = null;
        frame = null;
        desktop = null;
        window = null;
        base.OnUnloaded(e);
    }

    /// <summary>Reports a compositor failure only if its scene is still current.</summary>
    void ReportError(StageFrame failed, Exception error) => Dispatcher.UIThread.Post(() =>
    {
        if (frame == failed)
            desktop?.StageFailed(error);
    });

    void ScalingChanged(object? sender, EventArgs e) => Schedule();

    /// <summary>Refreshes the render snapshot when the relevant window state changes.</summary>
    void WindowChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TopLevel.ClientSizeProperty || e.Property == Window.WindowStateProperty)
            Schedule();
    }

    /// <summary>Coalesces changes from one input event into a single scene update.</summary>
    void Schedule()
    {
        if (scheduled)
            return;

        scheduled = true;
        Dispatcher.UIThread.Post(PresentStage, DispatcherPriority.Render);
    }

    /// <summary>Publishes the latest scene and physical viewport to the compositor.</summary>
    void PresentStage()
    {
        scheduled = false;

        if (window == null || visual == null)
            return;

        var size = window.ClientSize;
        var pixels = PixelSize.FromSize(size, window.RenderScaling);
        bool visible = window.WindowState != WindowState.Minimized && pixels.Width > 0 && pixels.Height > 0;
        var scene = visible ? desktop?.CreateScene() ?? DataContext as StageScene : null;
        visual.Size = scene == null ? default : new((float)size.Width, (float)size.Height);
        frame = new StageFrame(scene, pixels, window.RenderScaling);
        visual.SendHandlerMessage(frame);
    }

    /// <summary>Includes the composition visual at its usual position in a window screenshot.</summary>
    /// <param name="image">Destination bitmap for the complete window.</param>
    /// <param name="root">Root visual whose controls and overlays should appear in the capture.</param>
    public void Capture(RenderTargetBitmap image, Visual root)
    {
        if (scheduled)
            PresentStage();

        capturing = true;

        try
        {
            image.Render(root);
        }
        finally
        {
            capturing = false;
        }
    }

    /// <summary>
    /// Inserts the stage in the control tree only during an offscreen screenshot traversal.
    /// </summary>
    public override void Render(DrawingContext context)
    {
        if (capturing && frame?.Scene != null)
            context.Custom(frame);
    }
}
