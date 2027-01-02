using System.Diagnostics;

namespace Karaokous;

/// <summary>
/// Synchronizes a performance or browser preview with its audio clock and manages seeks
/// across render frames.
/// </summary>
internal sealed class Stage : IDisposable
{
    readonly Lock seekGate = new();
    readonly Canvas canvas;
    readonly StageView view;
    readonly Settings settings;
    readonly Chart? chart;
    readonly Part[] parts;
    readonly LyricDisplay? lyrics;

    /// <summary>Switches the active performance between lyrics and original subtitles.</summary>
    /// <returns>Message describing the resulting mode or why switching is unavailable.</returns>
    public string ToggleLyrics() => lyrics!.Toggle();

    public Song Song { get; }
    public AudioPlayer Audio { get; }

    /// <summary>Whether the first selected part contains notes for a guide tone.</summary>
    public bool HasPitch => parts.FirstOrDefault()?.Lines.Any(p => p.Notes.Any(n => n.Pitch.HasValue)) == true;
    public bool HasVideo => view.HasVideo;

    /// <summary>Height of the seek area in stage units, or zero without a known duration.</summary>
    public double ProgressHeight => Audio.Duration > 0 ? view.ProgressHeight : 0;

    /// <summary>
    /// Per-chart lyric offset in milliseconds. This does not change the recording or the chart.
    /// </summary>
    public int Gap => settings.Gaps.GetValueOrDefault(Song.File);

    /// <summary>
    /// Stage time in seconds after the global video delay and before the individual lyric offset.
    /// </summary>
    public double Position => Audio.Position - settings.VideoDelayMs * .001;

    /// <summary>
    /// Opens the audio clock and prepares the selected parts, reusing an existing stage when
    /// available.
    /// </summary>
    /// <param name="canvas">Theme canvas shared with the compositor.</param>
    /// <param name="settings">Live timing, volume and visual preferences.</param>
    /// <param name="song">Library entry supplying the audio, video and artwork.</param>
    /// <param name="chart">Parsed chart for a performance, or null for browser playback.</param>
    /// <param name="parts">Vocal parts to display in the chosen singer order.</param>
    /// <param name="start">Initial audio time in seconds, including any lead-in.</param>
    /// <param name="prepared">Optional background and decoder transferred from the part picker.</param>
    /// <param name="singleSinger">An explicit part selection always uses the filtered chart.</param>
    public Stage(Canvas canvas, Settings settings, Song song, Chart? chart, Part[] parts, double start,
        StageView? prepared = null, bool singleSinger = false)
    {
        this.canvas = canvas;

        // BrowserPlayback retires preview scenes on the UI thread, so the
        // preview worker never needs to mutate the shared render canvas.
        if (chart != null)
            canvas.StopDrawing();

        this.settings = settings;
        this.chart = chart;
        this.parts = parts;
        Song = song;
        view = prepared ?? new StageView(canvas, settings, song, preview: chart == null);

        if (chart != null)
            lyrics = new LyricDisplay(canvas, settings, chart, parts, singleSinger);

        try
        {
            var mode = chart == null ? AudioMode.Preview : AudioMode.Performance;
            Audio = new AudioPlayer(settings, song, parts.FirstOrDefault(), start, mode);
        }
        catch
        {
            lyrics?.Dispose();
            if (prepared == null)
                view.Dispose();
            throw;
        }

        if (prepared == null)
            view.OpenVideo(Position);
    }

    /// <summary>
    /// Changes and saves the per-song timing offset and keeps the audible guide in sync.
    /// </summary>
    /// <param name="change">Signed delta in milliseconds, or null to reset the offset.</param>
    public void AdjustGap(int? change)
    {
        settings.Gaps[Song.File] = change == null ? 0 : Math.Clamp(Gap + change.Value, -60000, 60000);
        Audio.GapMs = Gap;
        settings.SaveSongs();
    }

    /// <summary>
    /// Moves both clocks together while keeping queued paints of this song valid.
    /// </summary>
    /// <param name="time">Absolute playback position in seconds.</param>
    public void Seek(double time)
    {
        lock (seekGate)
        {
            Audio.Seek(Math.Max(0, time));
            lastFrame = 0;
            view.OpenVideo(Position);
        }
    }

    /// <summary>
    /// Seeks to the adjacent section marker or moves five seconds when there is no suitable
    /// marker.
    /// </summary>
    /// <param name="direction">Positive to go forward, otherwise backward.</param>
    public void Jump(int direction)
    {
        // Avoid jumping back to the marker we just crossed. Without a
        // suitable section marker, the same shortcut skips five seconds.
        double time = Position;
        double[] sections = chart?.Sections ?? [];
        double target = direction > 0
            ? sections.FirstOrDefault(section => section > time + .5, time + 5)
            : sections.LastOrDefault(section => section < time - 2, time - 5);

        Seek(target);
    }

    /// <summary>Returns the earliest current or upcoming line start across all selected singers.</summary>
    double NextLine(double time)
    {
        double next = double.PositiveInfinity;

        foreach (var part in parts)
            foreach (var line in part.Lines)
            {
                if (line.End < time)
                    continue;

                next = Math.Min(next, line.Start);
                break;
            }

        return next;
    }

    /// <summary>Moves past a long instrumental break while retaining a lead-in to the next line.</summary>
    public bool SkipBreak()
    {
        var next = NextLine(Position - Gap * .001);

        if (!double.IsFinite(next))
            return false;
        if (next + Gap * .001 > Position + 4)
            Seek(next + Gap * .001 - 3);

        return true;
    }

    long lastFrame;
    double displayedTime;

    /// <summary>
    /// Interpolates within one SDL block without allowing visuals to run ahead of audible
    /// playback.
    /// </summary>
    /// <param name="time">Current audio position in seconds after the global video delay.</param>
    /// <returns>Display time in seconds, at most one audio block behind the clock.</returns>
    /// <remarks>
    /// SDL takes audio in blocks of about 21 ms. Interpolate within the
    /// current block so a fast display can draw each step of the animation.
    /// Never run ahead of audio, even if the decoder stalls.
    /// </remarks>
    double DisplayPosition(double time)
    {
        long now = Stopwatch.GetTimestamp();

        if (lastFrame == 0 || Audio.Paused)
            displayedTime = time;
        else
        {
            double elapsed = Stopwatch.GetElapsedTime(lastFrame, now).TotalSeconds;
            displayedTime = Math.Clamp(displayedTime + elapsed, time - AudioDevice.BlockSeconds, time);
        }

        lastFrame = now;

        return displayedTime;
    }

    /// <summary>Samples the playback clock once for the background, progress bar and lyrics.</summary>
    /// <param name="showLyrics">Whether to draw the selected vocal parts over the background.</param>
    /// <param name="autoplay">Whether to show the autoplay prompt after the last cue.</param>
    public void Draw(bool showLyrics = true, bool autoplay = false)
    {
        double time;
        lock (seekGate)
        {
            time = Position;
            view.DrawBackground(time, playing: !Audio.Paused);
            if (chart == null)
                return;

            time = DisplayPosition(time);
        }

        double lyricTime = time - Audio.GapMs * .001;

        if (showLyrics)
            lyrics!.Draw(lyricTime);

        view.DrawClock(time, Audio.Duration, NextLine(lyricTime) - lyricTime, autoplay);
    }

    public void Dispose()
    {
        if (chart != null)
            canvas.StopDrawing();

        lyrics?.Dispose();
        view.Dispose();
        Audio.Dispose();
    }
}
