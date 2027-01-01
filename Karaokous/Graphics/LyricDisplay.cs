using System.Diagnostics;

namespace Karaokous;

/// <summary>Switches views at the same playback time without changing the saved preference.</summary>
internal sealed class LyricDisplay : IDisposable
{
    readonly Canvas canvas;
    readonly Lyrics lyrics;
    readonly AssRenderer? subtitles;
    readonly bool singleSinger;
    volatile bool useSubtitles;

    public LyricDisplay(Canvas canvas, Settings settings, Chart chart, Part[] parts, bool singleSinger)
    {
        this.canvas = canvas;
        this.singleSinger = singleSinger;
        lyrics = new Lyrics(canvas, parts, settings, chart.Translations);
        if (singleSinger || chart.Subtitles == null)
            return;

        try
        {
            if (chart.Subtitles.ToAss(parts) is { } script)
            {
                subtitles = new AssRenderer(script, canvas.Theme, chart.Subtitles.Folder);
                useSubtitles = settings.Lyrics.Rendering == RenderingMode.Subtitles;
            }
        }
        catch (Exception error)
        {
            // Conversion and native loading are optional. Keep the playable chart.
            Trace.TraceWarning("Subtitle rendering unavailable: {0}", error.Message);
        }
    }

    public RenderingMode Mode => useSubtitles ? RenderingMode.Subtitles : RenderingMode.Karaokous;

    public string Toggle()
    {
        if (singleSinger)
            return "Karaokous • Single singer";
        if (subtitles == null)
            return "Karaokous • Subtitles unavailable";

        useSubtitles = !useSubtitles;
        return Mode.ToString();
    }

    public void Draw(double time)
    {
        if (useSubtitles)
            subtitles!.Draw(canvas, time);
        else
            lyrics.Draw(time);
    }

    public void Dispose()
    {
        subtitles?.Dispose();
        lyrics.Dispose();
    }
}
