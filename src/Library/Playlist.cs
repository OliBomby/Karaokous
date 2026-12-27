namespace Karaokous;

internal sealed record Request(long Id, Song Song, string? Name, double Duration)
{
    public string? Singer => Name?.Trim().ToUpperInvariant();
}

internal sealed record Upcoming(Request Entry, double StartsIn, bool Confirmed);

internal sealed class Playlist(Settings settings)
{
    record Saved(long Id, string File, string? Name, double Duration, bool Confirmed);

    // The host and phone clients edit the same list. Each public operation
    // holds the lock through persistence, or returns a snapshot for display.
    readonly Lock gate = new();
    readonly List<Request> requests = [];
    readonly GuestScheduler scheduler = new();
    long version;
    public long Revision => Interlocked.Read(ref version);

    long nextId;
    // The first confirmedCount entries keep their slots during automatic scheduling.
    int confirmedCount;
    string? currentSinger;
    double secondsUntilNext;

    public void Restore(Song[] library)
    {
        var index = library.ToDictionary(s => s.File);
        lock (gate)
        {
            Interlocked.Increment(ref version);
            foreach (var row in Storage.Load<List<Saved>>("queue.json"))
            {
                if (!index.TryGetValue(row.File, out var song)) continue;
                requests.Add(new(row.Id, song, row.Name, row.Duration));
                if (row.Confirmed) confirmedCount++;
                nextId = Math.Max(nextId, row.Id);
            }
        }
    }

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

    public int Count
    {
        get
        {
            lock (gate) return requests.Count;
        }
    }

    public void Add(Song song, double duration, string? name = null)
    {
        lock (gate)
        {
            const double fallbackDuration = 180;
            double seconds = duration >= 1 ? duration : fallbackDuration;
            var entry = new Request(++nextId, song, name?.Trim(), seconds);

            if (name == null)
            {
                // A host insertion goes immediately after the promised turns.
                requests.Insert(confirmedCount, entry);
                confirmedCount++;
            }
            else requests.Add(entry);

            Update();
        }
    }

    // IDs disambiguate duplicate songs after another phone moves a request.
    public Request? Edit(int index, long? id, int? destination = null)
    {
        lock (gate)
        {
            if (index < 0 || index >= requests.Count) return null;
            if (destination < 0 || destination >= requests.Count) return null;

            var entry = requests[index];
            if (id != null && id != entry.Id) return null;

            requests.RemoveAt(index);
            if (destination is int target) requests.Insert(target, entry);
            else if (index < confirmedCount) confirmedCount--;

            // Preserve a manual move. Removing a request frees up a turn.
            Update(reorder: destination == null);
            return entry;
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            requests.Clear();
            confirmedCount = 0;
            Save();
        }
    }

    public void Shuffle()
    {
        lock (gate)
        {
            var shuffled = requests.ToArray();
            Random.Shared.Shuffle(shuffled);
            requests.Clear();
            requests.AddRange(shuffled);
            Save();
        }
    }

    public void Reconsider()
    {
        lock (gate)
        {
            if (Confirm()) Save();
        }
    }

    public bool Start(Request? entry, double duration)
    {
        lock (gate)
        {
            // Leave the request visible while the host selects parts. A phone
            // can still move or cancel it until playback actually starts.
            if (entry != null)
            {
                int index = requests.FindIndex(r => r.Id == entry.Id);
                if (index < 0) return false;
                requests.RemoveAt(index);
                if (index < confirmedCount) confirmedCount--;
            }
            currentSinger = entry?.Singer;
            secondsUntilNext = duration + settings.Timeout;
            Update();
            return true;
        }
    }

    public void Progress(double left, double elapsed)
    {
        lock (gate)
        {
            secondsUntilNext = left + settings.Timeout;
            if (currentSinger != null && elapsed > 0)
                scheduler.RecordSingingTime(currentSinger, elapsed, requests);
            if (Confirm()) Save();
        }
    }

    public void Finish()
    {
        lock (gate)
        {
            currentSinger = null;
            secondsUntilNext = 0;
            Update();
        }
    }

    bool Confirm()
    {
        int count = GuestScheduler.CountConfirmed(requests, secondsUntilNext, settings.Timeout, settings.Horizon);
        if (count <= confirmedCount) return false; // Never revoke a promised turn.

        confirmedCount = count;
        return true;
    }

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

    void Save()
    {
        Interlocked.Increment(ref version);
        Storage.Save("queue.json", requests.Select((r, i) =>
            new Saved(r.Id, r.Song.File, r.Name, r.Duration, i < confirmedCount)));
    }
}
