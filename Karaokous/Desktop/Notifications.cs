using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Karaokous;

/// <summary>Publishes temporary status text and error messages to the current window.</summary>
internal sealed class Notifications : ObservableObject, IDisposable
{
    IDisposable? expiry;

    public string? Message { get; private set => SetProperty(ref field, value); }

    /// <summary>Shows an error on the UI thread.</summary>
    public void Report(Exception error)
    {
        Console.Error.WriteLine(error);
        Flash(error.Message.Split('\n')[0]);
    }

    /// <summary>Displays a bounded message and starts a fresh expiry timer.</summary>
    /// <param name="text">Status to show for three seconds. Only the first 140 characters fit the notification.</param>
    public void Flash(string text)
    {
        expiry?.Dispose();
        Message = text.Length > 140 ? text[..140] : text;
        expiry = DispatcherTimer.RunOnce(Clear, TimeSpan.FromSeconds(3));
    }

    /// <summary>Cancels expiry and removes the current message.</summary>
    public void Clear()
    {
        expiry?.Dispose();
        expiry = null;
        Message = null;
    }

    public void Dispose() => expiry?.Dispose();
}
