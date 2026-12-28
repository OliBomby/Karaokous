using SkiaSharp;

namespace Karaokous;

// The UI thread selects a song and its overlays. The compositor samples the
// audio clock each time it paints. A queued paint may outlive that song.
internal sealed class StageScene(Canvas canvas, Action draw)
{
    readonly Lock gate = new();
    bool closed;

    public bool Paint(SKCanvas target, int width, int height)
    {
        lock (gate)
        {
            if (closed) return false;

            canvas.Begin(target, width, height);
            try
            {
                draw();
                return canvas.NeedsAnotherFrame;
            }
            finally { canvas.End(); }
        }
    }

    // Wait for any current draw before releasing the decoder and images.
    public void Close()
    {
        lock (gate) closed = true;
    }
}
