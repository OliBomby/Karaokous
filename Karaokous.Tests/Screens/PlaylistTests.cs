using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Microsoft.Extensions.DependencyInjection;

namespace Karaokous.Tests;

/// <summary>Exercises guest scheduling and host edits against a changing queue.</summary>
public sealed class PlaylistTests
{
    [AvaloniaFact]
    public void LongPlaylistRowsKeepTheRequesterAndSongReadable()
    {
        using var profile = new TestProfile();
        using var host = DesktopHost.Create(new Settings());
        using var theme = new MenuTheme("default");
        var actions = new MenuActions(host.Services.GetRequiredService<Desktop>());
        var queue = host.Services.GetRequiredService<Playlist>();
        var menu = new PlaylistViewModel(queue);
        var song = new Song("a", "Ava Ellis", "Night Drive", "");
        var credits = string.Join(", ", Enumerable.Repeat("Ava Ellis, Blue Quay", 50));
        var festival = song with { Artist = credits, Title = "Night Drive (Festival Edition)" };
        queue.Add(song, 180, "Sam");
        queue.Add(festival, 180, "Jo");
        queue.Add(song with { Repository = "remote", Title = new string('W', 150) }, 180, "Alex");

        menu.RefreshView(theme, actions, 768);
        var rows = menu.Rows;
        Assert.Equal(rows[0].Title, rows[0].DisplayTitle);
        Assert.Equal("#2: [Jo] " + festival.Caption, rows[1].Title);
        Assert.StartsWith("#2: [Jo] Ava Ellis, Blue Quay", rows[1].DisplayTitle);
        Assert.EndsWith("... - " + festival.Title, rows[1].DisplayTitle);
        Assert.StartsWith("#3: [Alex] W", rows[2].DisplayTitle);
        Assert.EndsWith("...  [Remote]", rows[2].DisplayTitle);
        foreach (var row in rows)
        {
            var ink = theme.Label(row.Face, row.DisplayTitle);
            Assert.True(ink.Advance * row.TextHeight * .5 <= PlaylistViewModel.TitleWidth * ink.Height);
        }
    }

    [Fact]
    public void EmptyPlaylistActionsDuringStartupLeaveSavedRequestsIntact()
    {
        using var profile = new TestProfile();
        var song = profile.CreateSong().Song;
        var settings = new Settings { Horizon = 61 };
        var previous = new Playlist(settings);
        previous.Add(song, 120, "Alex");
        var expected = Assert.Single(previous.Snapshot());

        var queue = new Playlist(settings);
        var menu = new PlaylistViewModel(queue);
        menu.HandleKey(Key.S, ctrl: true);
        menu.HandleKey(Key.Left, ctrl: false);
        menu.ChooseAction(2); // Shuffle
        menu.HandleKey(Key.Left, ctrl: false);
        menu.ChooseAction(3); // Clear and exit
        queue.Restore([song]);

        Assert.Equal(expected, Assert.Single(queue.Snapshot()));
        int changes = 0;
        queue.Changed += () => changes++;
        queue.Shuffle();
        Assert.Equal(0, changes);
    }

    [Fact]
    public void AudioLengthDeterminesGuestPriorityAndWaitsEvenWithChartCutoffs()
    {
        using var profile = new TestProfile();
        var shortSong = profile.CreateSong(withAudio: true).Song with { End = 180 };
        var longerFile = Path.Combine(profile.Songs, "long.wav");
        using var silence = MediaTools.Ffmpeg("-f", "lavfi", "-i", "anullsrc=d=6", longerFile);
        silence.WaitForExit();
        Assert.Equal(0, silence.ExitCode);
        var longSong = shortSong with { File = "long.txt", Audio = longerFile, End = 1 };
        var settings = new Settings { Horizon = 0, Timeout = 10 };
        var queue = new Playlist(settings);
        queue.Add(longSong, "Alex");
        queue.Add(shortSong, "Bea");
        queue.Add(shortSong, "Bea");

        var rows = queue.Snapshot();
        Assert.Equal("Bea", rows[0].Entry.Name);
        Assert.Equal("Alex", rows[1].Entry.Name);
        Assert.InRange(rows[1].StartsIn, 12.98, 13.02);
        Assert.InRange(rows[2].StartsIn, 28.98, 29.02);

        // A queue saved by a previous version may still contain a millisecond cutoff.
        queue.Clear();
        queue.Add(shortSong, 180000, "Guest");
        var restored = new Playlist(settings);
        restored.Restore([shortSong]);
        Assert.InRange(Assert.Single(restored.Snapshot()).Entry.Duration, 2.98, 3.02);
    }

    [Fact]
    public void SchedulesGuestRequests()
    {
        using var profile = new TestProfile();
        var song = profile.CreateSong().Song;

        var scheduler = new GuestScheduler();
        List<Request> requests =
        [
            new(1, song, "Alex", 120), // already confirmed
            new(2, song, "Alex", 30),
            new(3, song, null, 45),    // the host holds this slot
            new(4, song, "Bea", 90),
            new(5, song, "Chris", 30),
            new(6, song, " bea ", 10),
            new(7, song, "Dana", 180)
        ];

        scheduler.Arrange(requests, confirmedCount: 1, currentSinger: "CHRIS", remainingSeconds: 60);

        long[] expected = [1, 4, 3, 7, 5, 6, 2];

        Assert.True(requests.Select(r => r.Id).SequenceEqual(expected),
            "first turns, host slots, promised turns and per-singer order");
        scheduler.Arrange(requests, 1, "CHRIS", 60);
        Assert.True(requests.Select(r => r.Id).SequenceEqual(expected), "forecasting twice leaves the order intact");

        // A previous forecast alone cannot push a guest behind a first-time singer.
        List<Request> tied = [new(9, song, "New", 60), new(8, song, "Alex", 60.0001)];

        scheduler.Arrange(tied, 0, null, 0);
        Assert.True(tied[0].Id == 8, "request ID decides a tie within a millisecond");
        scheduler.RecordSingingTime("ALEX", 15, tied);
        scheduler.Arrange(tied, 0, null, 0);
        Assert.True(tied[0].Id == 9, "actual singing time changes future priority");

        Assert.True(GuestScheduler.CountConfirmed(tied, 45, 15, 2) == 2, "include a turn starting exactly at the horizon");
        Assert.True(GuestScheduler.CountConfirmed(tied, 45.01, 15, 2) == 1, "include the inter-song delay in confirmations");
    }

    [Fact]
    public void EditingRequestsPreservesTheCurrentSelection()
    {
        using var profile = new TestProfile();
        var song = profile.CreateSong().Song;

        var settings = new Settings { Horizon = 0, Timeout = 10 };
        var q = new Playlist(settings);

        q.Add(song, 120, "Alex");
        q.Add(song, 120, " alex ");
        q.Add(song, 160, "Bea");

        var rows = q.Snapshot();

        Assert.True(rows[1].Entry.Name == "Bea" && rows[2].StartsIn == 300, "first turns, timeout and name folding");
        Assert.True(q.Edit(0, rows[1].Entry.Id) == null, "stale move rejected");
        q.Add(song, 50);
        Assert.True(q.Snapshot()[0].Confirmed && q.Snapshot()[0].Entry.Name == null, "host priority");

        var restored = new Playlist(settings);

        restored.Restore([song]);
        Assert.True(restored.Snapshot().SequenceEqual(q.Snapshot()), "queue persistence");

        var host = q.Snapshot()[0].Entry;

        q.Edit(0, host.Id);
        Assert.True(!q.Start(host, 50) && q.Count == 3, "cancel while choosing parts");
        Assert.True(q.Start(rows[0].Entry, 120) && q.Count == 2, "claim exactly once");
        settings.Horizon = 1;
        q.Progress(50, .5);
        Assert.True(q.Snapshot()[0] is { StartsIn: 60, Confirmed: true }, "inclusive confirmation horizon");
        q.Finish();
        settings.Horizon = 61;
        q.Reconsider();
        Assert.True(q.Snapshot().All(x => x.Confirmed), "confirm all");

        var menu = new PlaylistViewModel(q);
        var first = q.Snapshot()[0].Entry;

        menu.HandleKey(Key.Down, ctrl: true);
        Assert.True(menu.Index == 1 && q.Snapshot()[1].Entry == first, "playlist cursor follows a moved entry");

        q.Edit(1, first.Id);
        menu.HandleKey(Key.Enter, ctrl: false);
        Assert.True(menu.Index == 0, "selection stays in bounds after a phone cancels a request");

        Assert.True(PlaylistViewModel.StartTime(new(first, 3723, false)) == "~1:02:03", "tentative playlist hour");
        Assert.True(PlaylistViewModel.StartTime(new(first, 63, true)) == "01:03", "confirmed playlist minute");
    }

    [Fact]
    public void PopupActionsTrackRequestsByIdentity()
    {
        using var profile = new TestProfile();
        var song = profile.CreateSong().Song;
        var queue = new Playlist(new Settings());

        var menu = new PlaylistViewModel(queue);

        PlaylistViewModel.Result Press(Key key) => menu.HandleKey(key, ctrl: false);

        queue.Clear();
        queue.Add(song, 90, "Alex");
        queue.Add(song, 90, "Bea");

        var first = queue.Snapshot()[0].Entry;

        Assert.True(queue.Snapshot(limit: 1).Single().Entry == first, "preview only reads the requested number of rows");
        Press(Key.Right);
        Press(Key.Down); // Remove
        queue.Edit(0, first.Id, 1);
        Press(Key.Enter);
        Assert.True(queue.Snapshot().Single().Entry.Name == "Bea", "popup follows a request moved from a phone");

        Press(Key.Right);
        Press(Key.Down);
        queue.Edit(0, queue.Snapshot()[0].Entry.Id);
        queue.Add(song, 100, "Chris");
        Press(Key.Enter);
        Assert.True(queue.Snapshot().Single().Entry.Name == "Chris", "popup cannot remove a replacement request");

        Press(Key.Left);
        Assert.True(menu.HasPopup && !Press(Key.Escape).Browse && !menu.HasPopup, "dismiss options in place");
        Assert.True(Press(Key.Enter).Play?.Name == "Chris", "Enter still plays the highlighted request");
        Press(Key.Down);
        Press(Key.Enter);
        Assert.True(menu.HasPopup, "activate View more options");
        Press(Key.Down);
        Press(Key.Down);
        Press(Key.Down);
        Assert.True(Press(Key.Enter).Browse && queue.Count == 0, "clear and exit");

        var restored = new Playlist(new Settings());

        restored.Restore([song]);
        Assert.True(restored.Count == 0, "cleared playlist stays empty on restart");
    }
}
