namespace Karaokous;

internal sealed class SettingsView : KaraokeView<SettingsScreen>
{
    public override void Draw(Canvas canvas, FrameInfo frame)
    {
        Model.Draw(canvas, frame.Now);
        if (Model.ShowNotice) canvas.DrawGuestNotice(frame.Address, showCode: false);
        canvas.DrawLogo();
    }
}

internal sealed class BrowserView : KaraokeView<BrowserScreen>
{
    public override void Draw(Canvas canvas, FrameInfo frame)
    {
        Model.Draw(canvas, frame.IdleSeconds);
        if (!Model.Jukebox) canvas.DrawLogo();
    }
}

internal sealed class QueueView : KaraokeView<PlaylistMenu>
{
    public override void Draw(Canvas canvas, FrameInfo frame)
    {
        Model.Draw(canvas);
        canvas.DrawLogo();
    }
}

internal sealed class PartPickerView : KaraokeView<VocalMenu>
{
    public override void Draw(Canvas canvas, FrameInfo frame) => Model.Draw(canvas);
}

internal sealed class PerformanceView : KaraokeView<PerformanceScreen>
{
    public override void Draw(Canvas canvas, FrameInfo frame) => Model.Draw(canvas);
}
