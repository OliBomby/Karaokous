namespace Karaokous;

/// <summary>Chooses the video frame due at the audio clock and prepares the blurred bars, if needed.</summary>
internal sealed class VideoPlayer : IDisposable
{
    const double FadeSeconds = 2d / 3;
    const double HoldSeconds = .4;

    readonly string path;
    VideoDecoder decoder;
    bool awaitingReplacement;
    double next;
    VideoBlur? blur;

    public int Width => decoder.Width;
    public int Height => decoder.Height;
    public StageImage? Frame { get; private set; }
    public StageImage? Backdrop => blur?.Image;
    public double Opacity { get; private set; }
    public bool Finished { get; private set; }

    /// <summary>
    /// Opens the video at a position in seconds, holding the first frame for negative offsets.
    /// </summary>
    /// <param name="path">Path to the video stream.</param>
    /// <param name="position">Initial playback time in seconds including the video offset.</param>
    public VideoPlayer(string path, double position)
    {
        this.path = path;
        next = Math.Max(0, position);
        decoder = new VideoDecoder(path, next);
    }

    /// <summary>Restart decoding while Skia keeps the displayed frame and its blurred bars.</summary>
    /// <param name="position">Target time in seconds on the video clock.</param>
    public void Seek(double position)
    {
        double start = Math.Max(0, position);
        var replacement = new VideoDecoder(path, start);
        decoder.Dispose();
        decoder = replacement;
        next = start;
        Finished = false;
        awaitingReplacement = Frame != null;
    }

    /// <summary>Advances the picture without waiting for FFmpeg. Called on the render thread.</summary>
    /// <param name="canvas">Current viewport and source of redraw requests.</param>
    /// <param name="time">Playback position in seconds, including the video offset.</param>
    /// <param name="blurredBars">Whether to fill unused space with a blurred copy of the picture.</param>
    public void Update(Canvas canvas, double time, bool blurredBars)
    {
        if (Finished)
            return;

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

        if (awaitingReplacement)
        {
            // A seek can take several paints. Keep the last picture at its
            // original opacity until a frame arrives, even on repeated seeks.
            if (!advanced && time > 0 && decoder.HasMore)
            {
                canvas.RequestAnimationFrame();
                return;
            }

            // Before the clip or beyond EOF, return to the song artwork.
            if (!advanced)
            {
                Frame?.Dispose();
                Frame = null;
            }
            awaitingReplacement = false;
        }

        // Use the video clock so pauses freeze a fade and seeks into a clip
        // show the picture at its current opacity.
        Opacity = Frame == null ? 0 : Math.Clamp(time / FadeSeconds, 0, 1);

        if (next <= time && decoder.HasMore)
        {
            // Even a paused preview needs its first frame after a seek.
            canvas.RequestAnimationFrame();
        }
        else if (next <= time)
        {
            // At EOF, next marks the end of the last decoded frame, even
            // when the container's audio continues for much longer.
            double remaining = next + HoldSeconds + FadeSeconds - time;
            Opacity = Math.Clamp(remaining / FadeSeconds, 0, Opacity);

            if (Opacity == 0)
            {
                Finished = true;
                Frame?.Dispose();
                Frame = null;
            }
        }

        // A paused frame can acquire bars when the window is resized.
        bool hasBars = Width * canvas.PixelHeight != Height * canvas.PixelWidth;

        if (Frame == null || !blurredBars || !hasBars)
        {
            blur?.Dispose();
            blur = null;
        }
        else if (advanced || blur == null)
        {
            blur ??= new VideoBlur();
            blur.Update(Frame.Pixels, Width, Height);
        }
    }

    public void Dispose()
    {
        decoder.Dispose();
        Frame?.Dispose();
        blur?.Dispose();
    }
}
