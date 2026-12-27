using System.Diagnostics;

namespace Karaokous;

// A performance and a browser preview share the same playback clock. Only
// a performance needs the lyric layout, the timer and the grade-free ending.
internal sealed class Stage : IDisposable
{
    readonly Canvas canvas;
    readonly StageView view;
    readonly Settings settings;
    readonly Chart? chart;
    readonly Part[] parts;
    readonly Lyrics? lyrics;

    public Song Song { get; }
    public AudioPlayer Audio { get; }
    public bool HasVideo => view.HasVideo;
    public int Gap => settings.Gaps.GetValueOrDefault(Song.File);
    // The global video delay shifts the entire stage. The per-song gap
    // then adjusts only lyrics relative to that stage clock.
    public double Position => Audio.Position - settings.VideoDelayMs * .001;

    public Stage(Canvas canvas, Settings settings, Song song, Chart? chart, Part[] parts, double start,
        StageView? prepared = null)
    {
        this.canvas = canvas;
        canvas.StopDrawing();
        this.settings = settings;
        this.chart = chart;
        this.parts = parts;
        Song = song;
        view = prepared ?? new StageView(canvas, settings, song, preview: chart == null);
        if (chart != null) lyrics = new Lyrics(canvas, parts, settings);

        try
        {
            var mode = chart == null ? AudioMode.Preview : AudioMode.Performance;
            Audio = new AudioPlayer(settings, song, parts.FirstOrDefault(), start, mode);
        }
        catch
        {
            lyrics?.Dispose();
            throw;
        }
        if (prepared == null) view.OpenVideo(Position);
    }

    public void AdjustGap(int? change)
    {
        settings.Gaps[Song.File] = change == null ? 0 : Math.Clamp(Gap + change.Value, -60000, 60000);
        Audio.GapMs = Gap;
        settings.Save();
    }

    public void Seek(double t)
    {
        canvas.StopDrawing();
        Audio.Seek(Math.Max(0, t));
        lastFrame = 0;
        view.OpenVideo(Position);
    }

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

    // A line already in progress counts. Take the earliest cue across all singers.
    double NextLine(double time)
    {
        double next = double.PositiveInfinity;
        foreach (var part in parts)
            foreach (var line in part.Lines)
            {
                if (line.End < time) continue;
                next = Math.Min(next, line.Start);
                break;
            }
        return next;
    }

    public bool SkipBreak()
    {
        var next = NextLine(Position - Gap * .001);
        if (!double.IsFinite(next)) return false;
        if (next + Gap * .001 > Position + 4) Seek(next + Gap * .001 - 3);
        return true;
    }

    long lastFrame;
    double displayedTime;

    // SDL takes audio in blocks of about 21 ms. Interpolate within the
    // current block so a fast display can draw each step of the animation.
    // Never run ahead of audio, even if the decoder stalls.
    double DisplayPosition(double time)
    {
        long now = Stopwatch.GetTimestamp();
        if (lastFrame == 0 || Audio.Paused) displayedTime = time;
        else
        {
            double elapsed = Stopwatch.GetElapsedTime(lastFrame, now).TotalSeconds;
            displayedTime = Math.Clamp(displayedTime + elapsed, time - AudioPlayer.DeviceBlockSeconds, time);
        }
        lastFrame = now;
        return displayedTime;
    }

    public void Draw(bool showLyrics = true)
    {
        double time = Position;
        view.DrawBackground(time, playing: !Audio.Paused);
        if (chart == null) return;

        time = DisplayPosition(time);
        double lyricTime = time - Audio.GapMs * .001;
        if (showLyrics) lyrics!.Draw(lyricTime);
        view.DrawClock(time, Audio.Duration, NextLine(lyricTime) - lyricTime);
    }

    public void Dispose()
    {
        canvas.StopDrawing();
        lyrics?.Dispose();
        view.Dispose();
        Audio.Dispose();
    }
}
