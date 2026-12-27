using static Karaokous.Canvas;

namespace Karaokous;

// Pre-song, pause and playlist menus all use the theme's instrument popup.
internal static class MenuOverlay
{
    // The popup and its hint share the same side margins. Line spacing is a
    // fraction of the font box because that box includes blank space.
    const double MaxWidth = .94 * Width;
    const double LineSpacing = .85;
    const double MaxHeightFraction = .56;

    static Glyph Option(Canvas canvas, string name, bool selected)
    {
        string style = selected ? "instrumentmenu_option_selected" : "instrumentmenu_option";
        return canvas.Text.Raster(name, canvas.Text.StyleFor(style), false);
    }

    public static void Draw(Canvas canvas, string[] items, int index, string hint, double bottomMargin = .08)
    {
        var labels = items.Select((item, i) => Option(canvas, item, i == index)).ToArray();

        // Half a row of vertical padding above and below, one row at each side.
        int rows = labels.Length + 1;
        double step = Math.Min(labels[index].Height * LineSpacing, canvas.Height * MaxHeightFraction / rows);
        double width = Math.Min(MaxWidth, labels.Max(label => label.Advance) + 2 * step);
        double height = rows * step;
        double textWidth = width - 2 * step;
        double left = (Width - width) / 2;
        double top = (canvas.Height - height) / 2;
        canvas.Draw(canvas.Image("instrumentmenu_bg.svg"), left, top, width, height);

        for (int i = 0; i < labels.Length; i++)
        {
            var label = labels[i];
            double scale = Math.Min(1, Math.Min(textWidth / label.Advance, step / (LineSpacing * label.Height)));
            double x = left + step + label.Advance * scale / 2;
            canvas.Text.Draw(label, x, top + (i + 1) * step, scale);
        }

        if (hint.Length > 0) DrawHint(canvas, hint, canvas.Height - bottomMargin * Width);
    }

    static void DrawHint(Canvas canvas, string hint, double y)
    {
        var text = canvas.Text;
        var style = text.StyleFor("instrumentmenu_comment");
        var lines = hint.Split('\n').Select(line => text.Raster(line, style, false)).ToArray();
        double width = lines.Max(line => line.Advance);
        double scale = Math.Min(1, MaxWidth / width);
        double step = lines[0].Height * scale;
        for (int i = 0; i < lines.Length; i++)
        {
            double x = (Width - (width - lines[i].Advance) * scale) / 2;
            text.Draw(lines[i], x, y + (i - (lines.Length - 1) / 2d) * step, scale);
        }
    }

    public static void DrawGroup(Canvas canvas, VoiceGrid grid, string[] names, int cursor, string hint)
    {
        var parts = names.Select((name, i) => Option(canvas, name, cursor == i + 1)).ToArray();

        // Start and Quit each take one full row. Keep the comment below the
        // panel clear of the stage borders, even on a short window.
        const double verticalMargins = .16 * Width;
        const double maxRowHeight = .046 * Width;
        const double maxGridWidth = .9 * Width;
        const double minPanelWidth = .25 * Width;
        const double panelPadding = .04 * Width;
        int rows = grid.Rows + 2;
        double step = Math.Min(maxRowHeight, Math.Max(1, canvas.Height - verticalMargins) / rows);
        double height = rows * step;

        // Preserve the original spacing on either side of each singer. The
        // theme used this space for microphone icons, even with no mics.
        double preferredCell = parts.Max(part => part.Advance) + 1.65 * step;
        double cell = Math.Min(maxGridWidth / grid.Columns, preferredCell);
        double inset = Math.Min(.76 * step, .22 * cell);
        double width = Math.Max(minPanelWidth, grid.Columns * cell + panelPadding);
        double top = (canvas.Height - height) / 2;
        canvas.Draw(canvas.Image("instrumentmenu_bg.svg"), (Width - width) / 2, top, width, height);

        void Center(Glyph glyph, double x, double y, double w, double h)
        {
            double scale = Math.Min(1, Math.Min(w / glyph.Advance, h / glyph.Height));
            canvas.Text.Draw(glyph, Width / 2 + x, canvas.Height / 2 + y, scale);
        }

        double edge = (height - step) / 2;
        double controlHeight = .63 * step;
        double controlWidth = width - .03 * Width;
        Center(Option(canvas, "Start", cursor == 0), 0, -edge, controlWidth, controlHeight);
        Center(Option(canvas, "Quit", cursor == names.Length + 1), 0, edge, controlWidth, controlHeight);
        for (int i = 0; i < parts.Length; i++)
        {
            var (x, y) = grid.Offset(i, cell, step);
            Center(parts[i], x, y, cell - 2 * inset, inset);
        }

        var comment = canvas.Text.Raster(hint, canvas.Text.StyleFor("instrumentmenu_comment"), false);
        double commentY = height / 2 + .04 * Width;
        Center(comment, 0, commentY, maxGridWidth, controlHeight);
    }
}
