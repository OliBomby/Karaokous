using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Karaokous;

internal sealed class StageRenderer(Action<StageFrame, Exception> reportError) : CompositionCustomVisualHandler
{
    StageFrame? frame;

    public override void OnMessage(object message)
    {
        frame = (StageFrame)message;
        Invalidate();
    }

    public override void OnAnimationFrameUpdate() => Invalidate();

    public override void OnRender(ImmediateDrawingContext context)
    {
        if (frame?.Scene == null) return;
        try
        {
            if (frame.Paint(context)) RegisterForNextAnimationFrameUpdate();
        }
        catch (Exception error)
        {
            reportError(frame, error);
            frame = null;
        }
    }
}

internal sealed record StageFrame(StageScene? Scene, PixelSize Size, double Scaling) : ICustomDrawOperation
{
    public bool Paint(ImmediateDrawingContext context)
    {
        if (Scene == null) return false;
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
