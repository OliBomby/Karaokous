using SkiaSharp;

namespace Karaokous;

/// <summary>
/// Serializes a render callback with scene retirement so queued paints cannot touch disposed
/// song resources.
/// </summary>
internal sealed class StageScene(Canvas canvas, Action draw, object? owner)
{
    readonly Lock gate = new();
    volatile Action render = draw;
    bool closed;

    public object? Owner { get; } = owner;

    /// <summary>Publishes a new callback without interrupting a paint already in progress.</summary>
    public void Update(Action next) => render = next;

    /// <summary>
    /// Draws a complete frame under the scene lock and releases the canvas even if drawing fails.
    /// </summary>
    /// <param name="target">Skia surface borrowed for this draw.</param>
    /// <param name="width">Output width in pixels.</param>
    /// <param name="height">Output height in pixels.</param>
    /// <returns>True if a further frame is needed. Retired scenes return false.</returns>
    public bool Paint(SKCanvas target, int width, int height)
    {
        lock (gate)
        {
            if (closed)
                return false;

            canvas.Begin(target, width, height);

            try
            {
                render();
                return canvas.NeedsAnotherFrame;
            }
            finally
            {
                canvas.End();
            }
        }
    }

    /// <summary>Waits for the last paint to finish and prevents later callbacks from drawing.</summary>
    public void Close()
    {
        lock (gate)
            closed = true;
    }
}
