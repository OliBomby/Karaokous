namespace Karaokous;

// Pause and playlist actions use the same themed, centered popup.
internal static class MenuOverlay
{
    public static void Draw(Canvas canvas, string[] items, int index, string hint, double bottomMargin = .08)
    {
        var text = canvas.Text;
        var normal = text.StyleFor("instrumentmenu_option");
        var selected = text.StyleFor("instrumentmenu_option_selected");
        var labels = items.Select((item, i) => text.Raster(item, i == index ? selected : normal, false)).ToArray();

        double step = labels[index].Height * .85;
        double width = labels.Max(label => label.Advance) + 2 * step;
        double height = (labels.Length + 1) * step;
        double left = (Canvas.Width - width) / 2;
        double top = (canvas.Height - height) / 2;
        canvas.Draw(canvas.Image("instrumentmenu_bg.svg"), left, top, width, height);

        for (int i = 0; i < labels.Length; i++)
            text.Draw(labels[i], left + step + labels[i].Advance / 2, top + (i + 1) * step);

        text.Label("instrumentmenu_comment", hint, Canvas.Width / 2, canvas.Height - bottomMargin * Canvas.Width, center: true);
    }
}
