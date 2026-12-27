using static Karaokous.Canvas;

namespace Karaokous;

// Pre-song, pause and playlist menus all use the theme's instrument popup.
internal static class MenuOverlay
{
    static Glyph Option(Canvas canvas, string name, bool selected)
    {
        string style = selected ? "instrumentmenu_option_selected" : "instrumentmenu_option";
        return canvas.Text.Raster(name, canvas.Text.StyleFor(style), false);
    }

    public static void Draw(Canvas canvas, string[] items, int index, string hint, double bottomMargin = .08)
    {
        var labels = items.Select((item, i) => Option(canvas, item, i == index)).ToArray();
        double step = Math.Min(labels[index].Height * .85, canvas.Height * .56 / (labels.Length + 1));
        double width = Math.Min(Width * .94, labels.Max(label => label.Advance) + 2 * step);
        double height = (labels.Length + 1) * step;
        double left = (Width - width) / 2;
        double top = (canvas.Height - height) / 2;
        canvas.Draw(canvas.Image("instrumentmenu_bg.svg"), left, top, width, height);

        for (int i = 0; i < labels.Length; i++)
        {
            var label = labels[i];
            double scale = Math.Min(1, Math.Min((width - 2 * step) / label.Advance, step / (.85 * label.Height)));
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
        double scale = Math.Min(1, .94 * Width / width);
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
        double step = Math.Min(.046 * Width, Math.Max(1, canvas.Height - .16 * Width) / (grid.Rows + 2));
        double cell = Math.Min(.9 * Width / grid.Columns, parts.Max(part => part.Advance) + 1.65 * step);
        double inset = Math.Min(.76 * step, .22 * cell);
        double width = Math.Max(.25 * Width, grid.Columns * cell + .04 * Width);
        double height = (grid.Rows + 2) * step;
        double top = (canvas.Height - height) / 2;
        canvas.Draw(canvas.Image("instrumentmenu_bg.svg"), (Width - width) / 2, top, width, height);

        void Center(Glyph glyph, double x, double y, double w, double h)
        {
            double scale = Math.Min(1, Math.Min(w / glyph.Advance, h / glyph.Height));
            canvas.Text.Draw(glyph, Width / 2 + x, canvas.Height / 2 + y, scale);
        }

        double edge = (height - step) / 2;
        double controlWidth = width - .03 * Width;
        Center(Option(canvas, "Start", cursor == 0), 0, -edge, controlWidth, .63 * step);
        Center(Option(canvas, "Quit", cursor == names.Length + 1), 0, edge, controlWidth, .63 * step);
        for (int i = 0; i < parts.Length; i++)
        {
            var (x, y) = grid.Offset(i, cell, step);
            Center(parts[i], x, y, cell - 2 * inset, inset);
        }

        var comment = canvas.Text.Raster(hint, canvas.Text.StyleFor("instrumentmenu_comment"), false);
        Center(comment, 0, height / 2 + .04 * Width, .9 * Width, .63 * step);
    }
}
