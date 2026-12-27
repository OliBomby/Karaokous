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

    public string? ActiveMessage => age.IsRunning && age.Elapsed.TotalSeconds < 3 ? message : null;
}
