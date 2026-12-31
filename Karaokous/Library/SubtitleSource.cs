using System.Drawing;
using System.Globalization;
using YTSubConverter.Shared.Formats.Ass;
using YTSubConverter.Shared.Formats.Ttml;

namespace Karaokous;

internal enum SubtitleFormat { Ass, Ttml }

/// <summary>Original subtitle input. Convert only on playback, never while scanning the library.</summary>
internal sealed record SubtitleSource(string Text, SubtitleFormat Format, string? Folder = null)
{
    public string? ToAss(Part[] parts)
    {
        if (Format == SubtitleFormat.Ass)
            return Text;

        var document = new AssDocument(new TtmlDocument(new StringReader(Text)));
        var phrases = parts.SelectMany(p => p.Lines).Distinct().OrderBy(p => p.Start).ToArray();
        if (document.Lines.Count == 0 || document.Lines.Count != phrases.Length)
            return null;

        var epoch = new DateTime(2000, 1, 1);
        int index = 0;
        foreach (var line in document.Lines.OrderBy(l => l.Start))
        {
            var phrase = phrases[index++];
            var sections = line.Sections.Cast<AssSection>().ToArray();
            if (string.Concat(sections.Select(s => s.Text)) != string.Concat(phrase.Notes.Select(n => n.Text)))
                return null;

            // Music TTML spans use the recording clock. The converter handles the
            // styling and placement but can merge adjacent spans of the same style.
            line.Start = epoch.AddSeconds(phrase.Start);
            line.End = epoch.AddSeconds(phrase.End);
            if (phrase.Notes.Length == 1 || phrase.Notes.All(n => n.Start == phrase.Start))
                continue;

            line.Sections.Clear();
            // Quantize absolute offsets before subtracting. Rounding each duration
            // independently accumulates drift on long lines of short syllables.
            double Centiseconds(double time) => Math.Round((time - phrase.Start) * 100);

            int section = 0, offset = 0;
            for (int i = 0; i < phrase.Notes.Length; i++)
            {
                var note = phrase.Notes[i];
                double end = i + 1 < phrase.Notes.Length ? phrase.Notes[i + 1].Start : phrase.End;
                if (end < note.Start)
                    return null;
                var duration = TimeSpan.FromMilliseconds(10 * (Centiseconds(end) - Centiseconds(note.Start)));
                int remaining = note.Text.Length;
                while (remaining > 0)
                {
                    var span = (AssSection)sections[section].Clone();
                    int length = Math.Min(remaining, span.Text.Length - offset);
                    span.Text = span.Text.Substring(offset, length);
                    if (length > 0)
                    {
                        span.Duration = remaining == note.Text.Length ? duration : TimeSpan.Zero;
                        span.SecondaryColor = span.ForeColor.GetBrightness() > .8f ? Color.Gray : Color.White;
                        line.Sections.Add(span);
                    }
                    remaining -= length;
                    offset += length;
                    if (offset == sections[section].Text.Length)
                    {
                        section++;
                        offset = 0;
                    }
                }
            }
        }

        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        document.Save(writer);
        return writer.ToString();
    }
}
