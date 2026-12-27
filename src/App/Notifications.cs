using System.Diagnostics;

namespace Karaokous;

// One short message over the current screen. All calls run on the display thread.
internal sealed class Notifications
{
    readonly Stopwatch age = new();
    string message = "";

    public void Report(Exception error)
    {
        Console.Error.WriteLine(error);
        Flash(error.Message.Split('\n')[0]);
    }

    public void Flash(string text)
    {
        message = text.Length > 140 ? text[..140] : text;
        age.Restart();
    }

    public void Clear() => age.Reset();

    public void Draw(Canvas canvas)
    {
        if (!age.IsRunning || age.Elapsed.TotalSeconds >= 3) return;
        canvas.Box(193, 72, 980, 80, 195);
        canvas.Text.Label("mainmenu_option_selected", message, 683, 112, 920, .84, center: true);
    }
}
