using System.Globalization;
using static Karaokous.LyricLayout;

namespace Karaokous;

/// <summary>Measures the two lyric styles and wraps each phrase at the same words in both styles.</summary>
/// <param name="text">Stage text measurer and source of theme styles.</param>
/// <param name="parts">Vocal panels in this passage, in display order.</param>
/// <param name="settings">Presentation and wrapping preferences.</param>
/// <param name="arrangement">Source of per-phrase colors and symbols, or null for plain lyrics.</param>
internal sealed class LyricRows(TextPainter text, Part[] parts, Settings settings, VocalArrangement? arrangement)
{
    readonly LyricStyles styles = new(text, settings.Lyrics);
    readonly LyricPreferences options = settings.Lyrics;
    readonly bool[] hasReadings = parts.Select(part => HasReadings(part, settings.Lyrics)).ToArray();

    /// <summary>Style used once a line becomes current.</summary>
    public Style Current { get => field ??= styles.Theme(false); }

    /// <summary>Stationary previews keep the current font metrics so the words stay put on entry.</summary>
    public Style Preview
    {
        get
        {
            if (field == null)
            {
                var preview = styles.Theme(true);
                field = options.Transition == LineTransition.Slide ? preview : Current with { Fill = preview.Fill };
            }

            return field;
        }
    }

    /// <summary>Space above the main line for readings, in unscaled theme units.</summary>
    public double ReadingHeight => hasReadings.Contains(true) ? Current.Size * (options.ReadingSize / 100d + .12) : 0;

    /// <summary>Space below the main line for a second script, shared by all columns.</summary>
    public double RomanHeight => ShowRomanization ? Current.Size * (RomanizationScale + .18) : 0;

    /// <summary>Whether this passage has a second script to show below the main text.</summary>
    public bool ShowRomanization { get; } = settings.Lyrics.RomanizationBelow &&
        settings.Lyrics.Primary != PrimaryText.Romanization &&
        parts.Any(part => part.Lines.Any(line => line.Romanization.Length > 0));

    /// <summary>Reserves space only in columns that contain readings.</summary>
    /// <param name="voice">Zero-based panel index.</param>
    /// <returns>Unscaled reading height, or zero for a panel without readings.</returns>
    public double ReadingHeightFor(int voice) => hasReadings[voice] ? ReadingHeight : 0;

    /// <summary>Checks the selected script for visible pronunciation guides.</summary>
    /// <param name="part">Part whose phrases will be displayed.</param>
    /// <param name="options">Lyric display preferences for the performance.</param>
    /// <returns>True if a syllable needs extra space above it.</returns>
    static bool HasReadings(Part part, LyricPreferences options)
    {
        if (!options.Furigana || options.Primary == PrimaryText.Reading)
            return false;

        return part.Lines.Any(line => options.Main(line).Any(note => note.Reading.Length > 0));
    }

    /// <summary>Schedules the wrapped rows in onset order so interjections can fall between pieces of a phrase.</summary>
    /// <param name="phrases">Phrases for a single panel.</param>
    /// <param name="width">Available line width before scaling.</param>
    /// <returns>Wrapped rows in playback order, with preview timings and slots assigned.</returns>
    public Row[] Arrange(Phrase[] phrases, double width)
    {
        var rows = new List<Row>();

        foreach (var phrase in phrases)
            AddPhrase(rows, phrase, width);

        var ordered = rows.OrderBy(row => row.Start).ToArray();
        LyricTimeline.Schedule(ordered, options, parts.Length == 1);

        return ordered;
    }

    /// <summary>Reuses whole-phrase measurements unless a line break changes the shaping context.</summary>
    /// <param name="rows">Destination for the resulting rows.</param>
    /// <param name="phrase">Phrase to wrap and measure.</param>
    /// <param name="width">Available line width before scaling.</param>
    void AddPhrase(List<Row> rows, Phrase phrase, double width)
    {
        var notes = LyricText.ForDisplay(options.Main(phrase));
        var roman = ShowRomanization ? LyricText.ForDisplay(phrase.Romanization) : [];
        var current = Measure(notes, Current, phrase);
        var preview = Measure(notes, Preview, phrase);
        var currentLabel = LabelFor(phrase, Current);
        var previewLabel = LabelFor(phrase, Preview);
        double labelWidth = Math.Max(currentLabel?.Width ?? 0, previewLabel?.Width ?? 0);

        int consumed = 0;
        int firstRoman = 0;

        foreach (var line in Split(notes, current, preview, width - labelWidth))
        {
            consumed += line.Length;
            var below = RomanizationFor(roman, notes, consumed, ref firstRoman);

            var activeLine = line == notes ? current : Measure(line, Current, phrase);
            var previewLine = line == notes ? preview : Measure(line, Preview, phrase);
            var activeShape = Fit(activeLine, width, currentLabel);
            var previewShape = Fit(previewLine, width, previewLabel);

            rows.Add(new Row(line, activeShape, previewShape)
            {
                ReadingHeight = line.Any(note => note.Reading.Length > 0) ? ReadingHeight : 0,
                Romanization = below,
                RomanHeight = below.Length == 0 ? 0 : RomanHeight,
                RomanShape = below.Length == 0 ? null : Fit(Measure(below, Preview, phrase), width / RomanizationScale)
            });
        }
    }

    /// <summary>Leaves room for the singer label and the wider of the two styles at each syllable.</summary>
    /// <param name="notes">Syllables in singing order.</param>
    /// <param name="current">Measurements in the active style.</param>
    /// <param name="preview">Measurements in the upcoming style.</param>
    /// <param name="available">Unscaled width remaining after the label.</param>
    /// <returns>Groups of syllables that share one displayed row.</returns>
    IEnumerable<Syllable[]> Split(Syllable[] notes, Measurements current, Measurements preview, double available)
    {
        if (!settings.Wrap)
            return [notes];

        var widths = current.Bounds.Zip(preview.Bounds, (a, b) => Math.Max(a.Width, b.Width)).ToArray();
        return Wrap.Rows(notes, widths, Math.Max(1, available));
    }

    /// <summary>Assigns each romanized cue once by onset, even when a break cuts a word in the other script.</summary>
    /// <param name="roman">Romanized syllables in onset order.</param>
    /// <param name="notes">Main syllables before wrapping.</param>
    /// <param name="consumed">Number of main syllables through the end of this row.</param>
    /// <param name="first">First unassigned romanized syllable, advanced past this row.</param>
    /// <returns>The second-script syllables for the current row.</returns>
    static Syllable[] RomanizationFor(Syllable[] roman, Syllable[] notes, int consumed, ref int first)
    {
        int start = first;

        if (consumed == notes.Length)
        {
            first = roman.Length;
            return roman[start..];
        }

        // Treat onsets within a millisecond of the next row as part of that row.
        double boundary = notes[consumed].Start - .001;
        while (first < roman.Length && roman[first].Start < boundary)
            first++;

        return roman[start..first];
    }

    /// <summary>Unscaled glyph advances and reading centers in the same order as the syllables.</summary>
    /// <param name="Bounds">Start and advance of each syllable.</param>
    /// <param name="Inks">Resolved styles for normal and highlighted text.</param>
    /// <param name="Readings">Centers of reading characters relative to their base syllable.</param>
    sealed record Measurements((double X, double Width)[] Bounds, LyricStyles.Ink[] Inks, double[][] Readings);

    /// <summary>Widens the base syllable for emphasis or a long reading before choosing line breaks.</summary>
    /// <param name="notes">Syllables in singing order.</param>
    /// <param name="style">Font, outline and colors for this run.</param>
    /// <param name="phrase">Source phrase supplying the singer's color and symbols.</param>
    /// <returns>Positions and styles for the supplied syllables before fitting.</returns>
    Measurements Measure(Syllable[] notes, Style style, Phrase phrase)
    {
        var accent = arrangement?.Accent(phrase);
        bool preview = ReferenceEquals(style, Preview);
        bool combined = arrangement?.Combined == true;
        var inks = new LyricStyles.Ink[notes.Length];
        var bounds = text.Measure(notes, style);
        var readings = new double[notes.Length][];
        double shift = 0;

        for (int i = 0; i < notes.Length; i++)
        {
            var note = notes[i];
            inks[i] = styles.Resolve(accent, combined, note, style, preview);
            var font = inks[i].Normal;
            double advance = bounds[i].Width;

            if (font.Weight != style.Weight)
                advance = text.Measure([note], font)[0].Width;

            if (note.Reading.Length > 0 && ReadingHeight > 0)
            {
                var kana = text.Measure(note.Reading, font);
                double span = kana.Max(k => k.X + k.Width);
                readings[i] = kana.Select(k => k.X + k.Width / 2 - span / 2).ToArray();
                advance = Math.Max(advance, span * options.ReadingSize / 100 + 3);
            }

            double x = bounds[i].X + shift;
            shift += advance - bounds[i].Width;
            bounds[i] = (x, advance);
        }

        return new(bounds, inks, readings);
    }

    /// <summary>Measures complete text elements so emoji and variation selectors stay together.</summary>
    /// <param name="phrase">Source phrase supplying the singer's color and symbols.</param>
    /// <param name="style">Base style to tint with the singer's accent.</param>
    /// <returns>Measured marks including the trailing gap, or null for an unmarked line.</returns>
    SingerLabel? LabelFor(Phrase phrase, Style style)
    {
        if (arrangement?.Symbols(phrase) is not { } symbols)
            return null;

        if (arrangement.Accent(phrase) is { } color)
            style = style with { Fill = color };

        var elements = StringInfo.GetTextElementEnumerator(symbols);
        var pieces = new List<Syllable>();

        while (elements.MoveNext())
            pieces.Add(new(0, 0, elements.GetTextElement()));

        pieces.Add(new(0, 0, " "));
        var bounds = text.Measure([.. pieces], style);
        var marks = pieces.Select((piece, i) => (piece.Text, Center: bounds[i].X + bounds[i].Width / 2))
            .Where(mark => !string.IsNullOrWhiteSpace(mark.Text)).ToArray();

        return new(marks, style, bounds[^1].X + bounds[^1].Width);
    }

    /// <summary>Centers a line with its label and leaves room for the largest highlighted syllable.</summary>
    /// <param name="measured">Unscaled measurements for this row.</param>
    /// <param name="width">Available line width before scaling.</param>
    /// <param name="label">Optional prefix reserved for singer marks.</param>
    /// <returns>Centered positions and a scale that keeps the row within its panel.</returns>
    Shape Fit(Measurements measured, double width, SingerLabel? label = null)
    {
        var metrics = measured.Bounds;
        double prefix = label?.Width ?? 0;
        double middle = (prefix + metrics.Max(note => note.X + note.Width)) / 2;
        double zoom = options.Zoom / 100d;
        var centers = new double[metrics.Length];
        double edge = 0;

        for (int i = 0; i < metrics.Length; i++)
        {
            var note = metrics[i];
            centers[i] = prefix + note.X + note.Width / 2 - middle;
            edge = Math.Max(edge, Math.Abs(centers[i]) + zoom / 2 * note.Width);
        }

        if (label != null)
        {
            edge = Math.Max(edge, middle);
            label = label with { Left = -middle };
        }

        double scale = Math.Min(1, width / 2 / Math.Max(1, edge));
        return new Shape(centers, scale, edge * scale)
        {
            Inks = measured.Inks,
            Readings = measured.Readings,
            Label = label
        };
    }
}
