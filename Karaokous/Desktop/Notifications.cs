using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Karaokous;

// A new message always gets a full three seconds, including repeated saves.
internal sealed class Notifications : ObservableObject, IDisposable
{
    IDisposable? expiry;
    public string? Message { get; private set => SetProperty(ref field, value); }

    public void Report(Exception error)
    {
        Console.Error.WriteLine(error);
        Flash(error.Message.Split('\n')[0]);
    }

    public void Flash(string text)
    {
        expiry?.Dispose();
        Message = text.Length > 140 ? text[..140] : text;
        expiry = DispatcherTimer.RunOnce(Clear, TimeSpan.FromSeconds(3));
    }

    public void Clear()
    {
        expiry?.Dispose();
        expiry = null;
        Message = null;
    }

    public void Dispose() => expiry?.Dispose();
}
