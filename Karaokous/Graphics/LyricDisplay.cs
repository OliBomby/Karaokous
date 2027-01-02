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

    /// <summary>Prepares native subtitles when the performance includes all singers.</summary>
    /// <param name="canvas">Stage canvas used to draw the performance.</param>
    /// <param name="settings">Active playback and display preferences.</param>
    /// <param name="chart">Chart with optional subtitle source and translations.</param>
    /// <param name="parts">Selected parts in display order.</param>
    /// <param name="singleSinger">True when isolating a single singer from the chart.</param>
    public LyricDisplay(Canvas canvas, Settings settings, Chart chart, Part[] parts, bool singleSinger)
    {
        this.canvas = canvas;
        this.singleSinger = singleSinger;
        lyrics = new Lyrics(canvas, parts, settings, chart.Translations);
        if (singleSinger || chart.Subtitles is not { } source)
            return;

        try
        {
            subtitles = new AssRenderer(source.Text, canvas.Theme, source.Folder);
            useSubtitles = settings.Lyrics.Rendering == RenderingMode.Subtitles;
        }
        catch (Exception error)
        {
            // Keep the chart playable if libass cannot load the script.
            Trace.TraceWarning("Subtitle rendering unavailable: {0}", error.Message);
        }
    }

    /// <summary>Renderer currently in use, including any fallback from the saved preference.</summary>
    public RenderingMode Mode => useSubtitles ? RenderingMode.Subtitles : RenderingMode.Karaokous;

    /// <summary>Switches renderers for this performance when the original subtitles are available.</summary>
    /// <returns>Status message for the stage, including the reason a switch was unavailable.</returns>
    public string Toggle()
    {
        if (singleSinger)
            return "Karaokous - Single singer";
        if (subtitles == null)
            return "Karaokous - Subtitles unavailable";

        useSubtitles = !useSubtitles;
        return Mode.ToString();
    }

    /// <summary>Paints the active renderer without altering playback.</summary>
    /// <param name="time">Playback position in lyric seconds.</param>
    public void Draw(double time)
    {
        if (useSubtitles)
            subtitles!.Draw(canvas, time);
        else
            lyrics.Draw(time);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        subtitles?.Dispose();
        lyrics.Dispose();
    }
}
