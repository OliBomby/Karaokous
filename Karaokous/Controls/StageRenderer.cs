using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Karaokous;

/// <summary>
/// Drives playback on the Avalonia compositor, requesting another frame only while the scene
/// needs one.
/// </summary>
/// <param name="reportError">Posts a rendering failure and its originating frame back to the UI thread.</param>
internal sealed class StageRenderer(Action<StageFrame, Exception> reportError) : CompositionCustomVisualHandler
{
    StageFrame? frame;

    /// <summary>
    /// Replaces the render-thread snapshot when the UI publishes a new scene or viewport.
    /// </summary>
    public override void OnMessage(object message)
    {
        frame = (StageFrame)message;
        Invalidate();
    }

    public override void OnAnimationFrameUpdate() => Invalidate();

    /// <summary>
    /// Paints on the compositor and sends failures back with the identity of the affected scene.
    /// </summary>
    public override void OnRender(ImmediateDrawingContext context)
    {
        if (frame?.Scene == null)
            return;

        try
        {
            if (frame.Paint(context))
                RegisterForNextAnimationFrameUpdate();
        }
        catch (Exception error)
        {
            reportError(frame, error);
            frame = null;
        }
    }
}

/// <summary>
/// Immutable scene and viewport snapshot used by both the compositor and screenshot capture.
/// </summary>
/// <param name="Scene">Drawing callback for the current song, or null when the screen has no stage.</param>
/// <param name="Size">Dimensions of the target in physical pixels.</param>
/// <param name="Scaling">Number of device pixels per Avalonia layout unit.</param>
internal sealed record StageFrame(StageScene? Scene, PixelSize Size, double Scaling) : ICustomDrawOperation
{
    /// <summary>
    /// Leases Avalonia's Skia canvas, paints at device resolution and restores its previous
    /// transform.
    /// </summary>
    /// <param name="context">Avalonia drawing context for the current frame.</param>
    /// <returns>True when the stage requests another animation frame.</returns>
    public bool Paint(ImmediateDrawingContext context)
    {
        if (Scene == null)
            return false;

        using var lease = context.TryGetFeature<ISkiaSharpApiLeaseFeature>()?.Lease()
            ?? throw new InvalidOperationException("The karaoke stage requires a Skia drawing context.");

        // Theme coordinates already account for DPI. Keep Avalonia's clip
        // and origin, and return the shared canvas exactly as we found it.
        var canvas = lease.SkCanvas;
        using var restore = new SKAutoCanvasRestore(canvas, true);

        canvas.Scale((float)(1 / Scaling));

        return Scene.Paint(canvas, Size.Width, Size.Height);
    }

    public Rect Bounds => new(Size.ToSize(Scaling));

    public void Render(ImmediateDrawingContext context) => Paint(context);
    public bool HitTest(Point point) => false;
    public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);
    public void Dispose() { }
}
