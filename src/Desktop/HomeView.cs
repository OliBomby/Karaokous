namespace Karaokous;

internal sealed class HomeView : KaraokeView<HomeMenu>
{
    public override void Draw(Canvas canvas, FrameInfo frame)
    {
        var items = Model.Items;
        var current = items[Model.Selected];
        canvas.DrawMenuBackground((long)(frame.Now * 1000));
        canvas.Background(canvas.Image(current.Artwork));

        // Keep the theme's vertical offset and tighten the rows on short windows.
        double spacing = Math.Min(89, canvas.Height / 8);
        for (int i = 0; i < items.Length; i++)
        {
            double y = canvas.Height / 2 + (i - 1.55) * spacing;
            bool highlighted = i == Model.Selected;
            if (highlighted)
                canvas.Draw(canvas.Image("mainmenu_back_highlight.svg"), 164, y - 25, 306, 51);

            string style = highlighted ? "mainmenu_option_selected" : "mainmenu_option";
            canvas.Text.Label(style, items[i].Label, 205, y);
        }

        canvas.DrawMenuFooter(frame.Loaded ? current.Hint : "Scanning songs…");
        canvas.DrawGuestNotice(frame.Address, showCode: true);
        canvas.DrawLogo();
    }
}
