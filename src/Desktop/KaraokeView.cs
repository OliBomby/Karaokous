using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Karaokous;

internal readonly record struct FrameInfo(bool Loaded, double Now, double IdleSeconds, GuestAddress? Address);

// Each AXAML page is a focusable Avalonia control. Compose its theme layers
// together so translucent text, tinted backgrounds and video share one
// pixel grid. Only the finished frame crosses into Avalonia's compositor.
internal abstract class KaraokeView : Image
{
    WriteableBitmap? bitmap;

    protected KaraokeView()
    {
        Focusable = true;
        Stretch = Stretch.Fill;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
    }

    public abstract void Draw(Canvas canvas, FrameInfo frame);

    public void Present(FrameBuffer frame)
    {
        var size = new PixelSize(frame.Width, frame.Height);
        if (bitmap?.PixelSize != size)
        {
            bitmap?.Dispose();
            bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            Source = bitmap;
        }

        using (var buffer = bitmap.Lock())
            frame.CopyTo(buffer.Address, buffer.RowBytes);
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Source = null;
        bitmap?.Dispose();
        bitmap = null;
        base.OnDetachedFromVisualTree(e);
    }
}

internal abstract class KaraokeView<T> : KaraokeView where T : class
{
    protected T Model => (T)DataContext!;
}
