namespace Karaokous;

/// <summary>One queue entry. Repeated requests for the same song each receive a distinct ID.</summary>
/// <param name="Id">Stable identity retained when the request moves.</param>
/// <param name="Song">Library entry chosen for the turn.</param>
/// <param name="Name">Guest name, or null for a host choice.</param>
/// <param name="Duration">Estimated length in seconds, excluding the gap before the next turn.</param>
internal sealed record Request(long Id, Song Song, string? Name, double Duration)
{
    /// <summary>Normalized scheduling key for a guest, or null for a host request.</summary>
    public string? Singer => Name?.Trim().ToUpperInvariant();
}

/// <summary>
/// Snapshot of a request, its estimated wait in seconds and whether its position is
/// confirmed.
/// </summary>
internal sealed record Upcoming(Request Entry, double StartsIn, bool Confirmed);

/// <summary>
/// Serializes desktop and phone edits, persists the order and exposes stable snapshots for
/// display.
/// </summary>
/// <param name="settings">Profile supplying queue scheduling preferences.</param>
internal sealed class Playlist(Settings settings)
{
    /// <summary>On-disk request that can be resolved against the next library scan.</summary>
    /// <param name="Id">Persistent request identity.</param>
    /// <param name="File">Original chart path or mix key.</param>
    /// <param name="Name">Guest name, or null for a host request.</param>
    /// <param name="Duration">Estimated turn length in seconds.</param>
    /// <param name="Confirmed">Whether the turn's position is fixed.</param>
    /// <param name="MugenId">Optional chart identifier used to find moved copies.</param>
    internal record Saved(long Id, string File, string? Name, double Duration, bool Confirmed, Guid? MugenId = null);

    /// <summary>Reads the previous queue before resolving any song paths.</summary>
    /// <returns>Saved requests in queue order, or an empty array for a new profile.</returns>
    public static Saved[] LoadSaved() => Storage.Load<List<Saved>>("queue.json").ToArray();

    // The host and phone clients edit the same list. Each public operation
    // holds the lock through persistence, or returns a snapshot for display.
    readonly Lock gate = new();
    readonly List<Request> requests = [];
    readonly GuestScheduler scheduler = new();

    public event Action? Changed;

    /// <summary>Fires once per new or restored request, independent of subsequent queue edits.</summary>
    public event Action<Song>? Requested;

    long nextId;

    // The first confirmedCount entries keep their slots during automatic scheduling.
    int confirmedCount;
    string? currentSinger;
    double secondsUntilNext;

    /// <summary>
    /// Restores entries still present in the scanned library and resumes the request ID sequence.
    /// </summary>
    /// <param name="library">Current songs indexed by their chart paths.</param>
    public void Restore(Song[] library)
    {
        var index = library.ToDictionary(s => s.File);
        Restore(LoadSaved(), row => index.GetValueOrDefault(row.File));
    }

    /// <summary>Resolve charts and probe recordings without holding up menu or guest snapshots.</summary>
    /// <param name="rows">Requests in saved order.</param>
    /// <param name="resolve">Looks up a request or returns null to skip an unavailable chart.</param>
    public void Restore(Saved[] rows, Func<Saved, Song?> resolve)
    {
        var saved = new List<Request>();
        int confirmed = 0;
        foreach (var row in rows)
        {
            if (resolve(row) is not { } song)
                continue;

            // Older queues may contain a raw chart cutoff. Recheck the recording
            // on startup, preserving the request if the audio is temporarily unreadable.
            double duration;
            try
            {
                duration = MediaInfo.DurationOf(song);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                duration = row.Duration;
            }

            saved.Add(new(row.Id, song, row.Name, Estimate(duration)));
            if (row.Confirmed)
                confirmed++;
        }

        lock (gate)
        {
            requests.AddRange(saved);
            confirmedCount += confirmed;
            foreach (var entry in saved)
                nextId = Math.Max(nextId, entry.Id);
        }
        foreach (var entry in saved)
            Requested?.Invoke(entry.Song);
        Changed?.Invoke();
    }

    /// <summary>
    /// Copies the requested prefix of the queue with predicted start times, including time
    /// between turns.
    /// </summary>
    /// <param name="limit">Maximum number of rows needed by the caller.</param>
    public Upcoming[] Snapshot(int limit = int.MaxValue)
    {
        lock (gate)
        {
            double start = secondsUntilNext;
            var rows = new Upcoming[Math.Min(limit, requests.Count)];

            for (int i = 0; i < rows.Length; i++)
            {
                rows[i] = new(requests[i], start, i < confirmedCount);
                start += requests[i].Duration + settings.Timeout;
            }

            return rows;
        }
    }

    /// <summary>Number of waiting requests, excluding the current performance.</summary>
    public int Count
    {
        get
        {
            lock (gate)
                return requests.Count;
        }
    }

    static double Estimate(double duration) => duration > 0 && double.IsFinite(duration) ? duration : 180;

    /// <summary>Measures the recording before taking the queue lock for a host or phone request.</summary>
    public void Add(Song song, string? name = null) => Add(song, MediaInfo.DurationOf(song), name);

    /// <summary>Creates a distinct request, schedules it and saves the new order.</summary>
    /// <param name="song">Catalog entry chosen by the guest or host.</param>
    /// <param name="duration">Estimated playback length in seconds. Unknown lengths use three minutes.</param>
    /// <param name="name">Guest name, or null to insert a host choice after the confirmed turns.</param>
    public void Add(Song song, double duration, string? name = null)
    {
        lock (gate)
        {
            var entry = new Request(++nextId, song, name?.Trim(), Estimate(duration));

            if (name == null)
            {
                // A host insertion goes immediately after the promised turns.
                requests.Insert(confirmedCount, entry);
                confirmedCount++;
            }
            else
                requests.Add(entry);

            Update();
            Requested?.Invoke(song);
        }
    }

    /// <summary>
    /// Removes or moves a request after checking that the displayed index still refers to the
    /// expected entry.
    /// </summary>
    /// <param name="index">Zero-based row in the caller's snapshot.</param>
    /// <param name="id">Expected request ID, when supplied by the client.</param>
    /// <param name="destination">New row, or null to remove the entry.</param>
    /// <returns>The affected request, or null if the position or identity is stale.</returns>
    public Request? Edit(int index, long? id, int? destination = null)
    {
        lock (gate)
        {
            if (index < 0 || index >= requests.Count)
                return null;
            if (destination < 0 || destination >= requests.Count)
                return null;

            var entry = requests[index];

            if (id != null && id != entry.Id)
                return null;

            requests.RemoveAt(index);

            if (destination is int target)
                requests.Insert(target, entry);
            else if (index < confirmedCount)
                confirmedCount--;

            // Preserve a manual move. Removing a request frees up a turn.
            Update(reorder: destination == null);

            return entry;
        }
    }

    /// <summary>Removes all waiting requests and persists the empty queue.</summary>
    public void Clear()
    {
        lock (gate)
        {
            // Menus are usable before startup has loaded the saved requests.
            if (requests.Count == 0)
                return;
            requests.Clear();
            confirmedCount = 0;
            Save();
        }
    }

    /// <summary>Randomizes the waiting order at the host's request.</summary>
    public void Shuffle()
    {
        lock (gate)
        {
            if (requests.Count < 2)
                return;
            var shuffled = requests.ToArray();

            Random.Shared.Shuffle(shuffled);
            requests.Clear();
            requests.AddRange(shuffled);
            Save();
        }
    }

    /// <summary>Extends the confirmed prefix after changes to the scheduling horizon.</summary>
    public void Reconsider()
    {
        lock (gate)
        {
            if (Confirm())
                Save();
        }
    }

    /// <summary>Claims the selected request only when playback starts, after any part selection.</summary>
    /// <param name="entry">Queued turn to claim, or null for direct playback.</param>
    /// <param name="duration">Recording length in seconds.</param>
    /// <returns>False if the guest withdrew the request before the song started.</returns>
    public bool Start(Request? entry, double duration)
    {
        lock (gate)
        {
            // Leave the request visible while the host selects parts. A phone
            // can still move or cancel it until playback actually starts.
            if (entry != null)
            {
                int index = requests.FindIndex(r => r.Id == entry.Id);

                if (index < 0)
                    return false;

                requests.RemoveAt(index);

                if (index < confirmedCount)
                    confirmedCount--;
            }

            currentSinger = entry?.Singer;
            secondsUntilNext = duration + settings.Timeout;
            Update();

            return true;
        }
    }

    /// <summary>
    /// Updates waiting times and records the amount actually sung since the previous report.
    /// </summary>
    /// <param name="left">Seconds remaining at the new playback position.</param>
    /// <param name="elapsed">Seconds actually sung since the previous report, excluding time skipped by a seek.</param>
    public void Progress(double left, double elapsed)
    {
        lock (gate)
        {
            secondsUntilNext = left + settings.Timeout;

            if (currentSinger != null && elapsed > 0)
                scheduler.RecordSingingTime(currentSinger, elapsed, requests);
            if (Confirm())
                Save();
        }
    }

    /// <summary>Releases the current singer and updates the forecast for the next turn.</summary>
    public void Finish()
    {
        lock (gate)
        {
            currentSinger = null;
            secondsUntilNext = 0;
            Update();
        }
    }

    /// <summary>Extends the promised order without revoking an earlier confirmation.</summary>
    bool Confirm()
    {
        int count = GuestScheduler.CountConfirmed(requests, secondsUntilNext, settings.Timeout, settings.Horizon);

        if (count <= confirmedCount)
            return false; // Never revoke a promised turn.

        confirmedCount = count;

        return true;
    }

    /// <summary>Applies scheduling rules and saves the queue while holding the playlist lock.</summary>
    void Update(bool reorder = true)
    {
        if (reorder && confirmedCount < requests.Count)
        {
            double remaining = Math.Max(0, secondsUntilNext - settings.Timeout);
            scheduler.Arrange(requests, confirmedCount, currentSinger, remaining);
        }

        Confirm();
        Save();
    }

    /// <summary>
    /// Persists request identities and their confirmation state before notifying listeners.
    /// </summary>
    void Save()
    {
        Changed?.Invoke();
        Storage.Save("queue.json", requests.Select((r, i) =>
            new Saved(r.Id, r.Song.File, r.Name, r.Duration, i < confirmedCount, r.Song.MugenId)));
    }
}
