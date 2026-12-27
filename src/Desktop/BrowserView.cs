using Avalonia;
using Avalonia.Input.TextInput;

namespace Karaokous;

internal sealed class BrowserView : KaraokeView<BrowserScreen>
{
    public BrowserView()
    {
        var search = new SearchInput(this);
        TextInputMethodClientRequested += (_, e) => e.Client = search;
    }

    public override void Draw(Canvas canvas, FrameInfo frame)
    {
        Model.Draw(canvas, frame.IdleSeconds);
        if (!Model.Jukebox) canvas.DrawLogo();
    }

    // The browser accepts committed characters at the end of its search.
    // Let the system handle composition near the caption, including CJK input.
    sealed class SearchInput(BrowserView view) : TextInputMethodClient
    {
        public override Visual TextViewVisual => view;
        public override bool SupportsPreedit => false;
        public override bool SupportsSurroundingText => false;
        public override string SurroundingText => "";
        public override TextSelection Selection { get; set; }
        public override Rect CursorRectangle => new(view.Bounds.Width / 2, view.Bounds.Height - 42, 1, 24);
    }
}
