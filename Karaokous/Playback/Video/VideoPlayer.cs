namespace Karaokous;

/// <summary>Chooses the video frame due at the audio clock and prepares the blurred bars, if needed.</summary>
internal sealed class VideoPlayer : IDisposable
{
    readonly VideoDecoder decoder;
    double next;
    VideoBlur? blur;

    public int Width => decoder.Width;
    public int Height => decoder.Height;
    public StageImage? Frame { get; private set; }
    public StageImage? Backdrop => blur?.Image;

    /// <summary>
    /// Opens the video at a position in seconds, holding the first frame for negative offsets.
    /// </summary>
    public VideoPlayer(string path, double position)
    {
        next = Math.Max(0, position);
        decoder = new VideoDecoder(path, next);
    }

    /// <summary>Advances the picture without waiting for FFmpeg. Called on the render thread.</summary>
    /// <param name="canvas">Current viewport and source of redraw requests.</param>
    /// <param name="time">Playback position in seconds, including the video offset.</param>
    /// <param name="blurredBars">Whether to fill unused space with a blurred copy of the picture.</param>
    public void Update(Canvas canvas, double time, bool blurredBars)
    {
        bool advanced = false;

        while (next <= time && decoder.TryRead(out var frame))
        {
            next += 1d / VideoDecoder.FramesPerSecond;

            // Skip a late frame only when a newer one is already available.
            if (next <= time && decoder.HasFrame)
            {
                frame.Recycle();
                continue;
            }

            Frame?.Dispose();
            Frame = frame.BorrowImage();

            advanced = true;
        }

        // A paused frame can acquire bars when the window is resized.
        bool hasBars = Width * canvas.PixelHeight != Height * canvas.PixelWidth;

        if (!blurredBars || !hasBars)
        {
            blur?.Dispose();
            blur = null;
        }
        else if (Frame != null && (advanced || blur == null))
        {
            blur ??= new VideoBlur();
            blur.Update(Frame.Pixels, Width, Height);
        }

        // Even a still preview needs its first decoded frame after a seek.
        if (next <= time && decoder.HasMore)
            canvas.RequestAnimationFrame();
    }

    public void Dispose()
    {
        decoder.Dispose();
        Frame?.Dispose();
        blur?.Dispose();
    }
}
