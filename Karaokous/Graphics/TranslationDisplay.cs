using System.Globalization;

namespace Karaokous;

/// <summary>Line captions on the shared playback clock. A fixed margin keeps lyrics still between cues.</summary>
internal sealed class TranslationDisplay
{
    readonly Canvas canvas;
    readonly Style style;
    readonly bool top;
    readonly double scale;
    readonly Translation[] lines;
    readonly int peak;
    readonly List<string> active = [];

    /// <summary>Reduces a regional or three-letter language tag to its base language.</summary>
    /// <param name="code">Language tag from the chart or profile.</param>
    /// <returns>Lowercase language code, retaining unknown codes.</returns>
    static string Language(string code)
    {
        string language = code.Split('-', '_')[0].ToLowerInvariant();
        if (language.Length != 3)
            return language;
        try
        { return CultureInfo.GetCultureInfo(language).TwoLetterISOLanguageName; }
        catch (CultureNotFoundException) { return language; }
    }

    /// <summary>Selects matching captions and measures the maximum simultaneous line count.</summary>
    /// <param name="canvas">Stage canvas used to draw the performance.</param>
    /// <param name="settings">Active playback and display preferences.</param>
    /// <param name="translations">Available timed translations in all languages.</param>
    public TranslationDisplay(Canvas canvas, Settings settings, Translation[] translations)
    {
        this.canvas = canvas;
        var options = settings.Lyrics;
        top = options.TranslationPosition == TranslationPosition.Top;
        style = new LyricStyles(canvas.Text, options).Theme(false);
        scale = settings.LyricSize / 100d * options.TranslationSize / 100d;
        string language = Language(options.TranslationLanguage);
        var matching = translations.Where(t => Language(t.Language) == language).ToArray();
        // Prefer an exact language tag when both regional and generic captions exist.
        var exact = matching.Where(t => t.Language.Equals(options.TranslationLanguage, StringComparison.OrdinalIgnoreCase)).ToArray();
        lines = (exact.Length > 0 ? exact : matching)
            .SelectMany(t => t.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => t with { Text = s })).OrderBy(t => t.Start).ToArray();
        var ends = new PriorityQueue<double, double>();
        foreach (var line in lines)
        {
            while (ends.Count > 0 && ends.Peek() <= line.Start)
                ends.Dequeue();
            ends.Enqueue(line.End, line.End);
            peak = Math.Max(peak, ends.Count);
        }
    }

    double Margin => Math.Min(canvas.Height * .10, top ? 52 : 34);
    double Pitch => Math.Min(style.Size * scale * 1.32, canvas.Height * .24 / Math.Max(1, peak));

    /// <summary>Reserved stage height including the margin, zero when no captions match.</summary>
    public double Inset => peak == 0 ? 0 : Margin + Pitch * peak;

    /// <summary>Centers each active translation inside the reserved area.</summary>
    /// <param name="time">Playback position in lyric seconds.</param>
    public void Draw(double time)
    {
        active.Clear();
        foreach (var line in lines)
        {
            if (line.Start > time)
                break;
            if (time < line.End)
                active.Add(line.Text);
        }

        double pitch = Pitch;
        double y = (top ? Margin : canvas.Height - Margin - pitch * active.Count) + pitch / 2;
        foreach (string text in active)
        {
            var glyph = canvas.Text.Raster(text, style, true);
            double size = Math.Min(pitch / (style.Size * 1.32), Canvas.Width * .94 / Math.Max(1, glyph.Advance));
            canvas.Text.Draw(glyph, Canvas.Width / 2d, y, size);
            y += pitch;
        }
    }
}
