using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Karaokous;

// Only the video and karaoke stage need continuous pixel uploads. Menu
// controls are siblings in the visual tree and never enter this bitmap.
internal sealed class StageSurface : Image
{
    WriteableBitmap? bitmap;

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
