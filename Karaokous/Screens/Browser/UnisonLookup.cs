using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Karaokous;

/// <summary>Review one candidate at a time. Only an explicit second Enter installs its lyrics.</summary>
internal sealed class UnisonLookup(Song song, Unison service, BrowserPlayback playback, Action<bool> close) : ObservableObject, IDisposable
{
    readonly CancellationTokenSource cancellation = new();
    Unison.Candidate[] matches = [];
    Unison.Preview? preview;
    IDisposable? clock;
    bool busy;
    int index;

    public string Recording => song.Caption;
    public string Match { get; private set => SetProperty(ref field, value); } = "";
    public string Hint { get; private set => SetProperty(ref field, value); } = "Searching Unison…   Esc closes";
    public string Line { get; private set => SetProperty(ref field, value); } = "";
    public UnisonCredit? Credit { get; private set => SetProperty(ref field, value); }

    public async void Search()
    {
        busy = true;
        try
        {
            matches = await service.SearchAsync(song, cancellation.Token);
            if (cancellation.IsCancellationRequested)
                return;
            if (matches.Length == 0)
                Hint = "No synchronized lyrics found. Press Esc to return.";
            else
                Select(0);
        }
        catch (Exception error)
        {
            ShowError(error);
        }
        finally
        {
            busy = false;
        }
    }

    void Select(int step)
    {
        StopPreview();
        index = (index + step + matches.Length) % matches.Length;
        var match = matches[index];
        Match = $"{index + 1}/{matches.Length}   {match.Artist} — {match.Song}   ·   {match.Format} / {match.SyncType}";
        Hint = "↑ ↓ Choose a match     Enter Preview timing     Esc Close";
    }

    public async void Handle(Key key)
    {
        if (busy || matches.Length == 0)
            return;

        if (key is Key.Down or Key.Right or Key.Up or Key.Left)
        {
            Select(key is Key.Down or Key.Right ? 1 : -1);
            return;
        }

        if (key != Key.Enter)
            return;

        busy = true;
        try
        {
            if (preview != null)
            {
                preview.Save(song.Audio);
                close(true);
                return;
            }

            Hint = "Loading timing…   Esc closes";
            var token = cancellation.Token;
            var selected = matches[index];
            var result = await Task.Run(() => service.PreviewAsync(selected, MediaInfo.DurationOf(song), token), token);
            if (token.IsCancellationRequested)
                return;

            preview = result;
            Credit = result.Credit;
            Hint = $"Enter Save {Path.GetFileNameWithoutExtension(song.Audio)}.{preview.Format}     ↑ ↓ Other matches     Esc Cancel";
            var lines = preview.Chart.Parts[0].Lines;
            playback.PreviewAt(Math.Max(0, lines[0].Start - 1));
            clock = DispatcherTimer.Run(() =>
            {
                double now = playback.Position;
                var cue = lines.FirstOrDefault(l => now < l.End);
                Line = cue == null ? "" : $"{cue.Start:0.00}s   " + string.Concat(cue.Notes.Select(n =>
                    n.Start <= now && now < n.End ? $"【{n.Text}】" : n.Text));
                return true;
            }, TimeSpan.FromMilliseconds(50));
        }
        catch (Exception error)
        {
            ShowError(error);
        }
        finally
        {
            busy = false;
        }
    }

    void ShowError(Exception error)
    {
        if (!cancellation.IsCancellationRequested)
            Hint = $"{error.Message}   Esc closes";
    }

    void StopPreview()
    {
        clock?.Dispose();
        if (preview != null)
            playback.OpenBrowser();
        preview = null;
        Credit = null;
        Line = "";
    }

    public void Dispose()
    {
        cancellation.Cancel();
        cancellation.Dispose();
        StopPreview();
    }
}
