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
    readonly Dictionary<string, double> history = [];
    readonly HashSet<string> performed = [];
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
            if (currentSinger != null && elapsed > 0) RecordSingingTime(currentSinger, elapsed);
            if (Confirm()) Save();
        }
    }

    void RecordSingingTime(string singer, double elapsed)
    {
        // Everyone waiting earns the same share of the elapsed time. The
        // person on stage also spends the full duration of their turn.
        var participants = requests.Select(entry => entry.Singer)
            .OfType<string>()
            .Append(singer)
            .Distinct()
            .ToArray();

        double share = elapsed / participants.Length;
        foreach (string name in participants)
            history[name] = history.GetValueOrDefault(name) - share;

        history[singer] += elapsed;
        performed.Add(singer);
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
        // The setting is in minutes. Zero disables new confirmations and
        // the final choice (61) promises every turn regardless of wait time.
        if (settings.Horizon <= 0) return false;
        int before = confirmedCount;
        double start = secondsUntilNext;

        for (int i = 0; i < requests.Count; i++)
        {
            if (settings.Horizon <= 60 && start > settings.Horizon * 60) break;
            confirmedCount = Math.Max(confirmedCount, i + 1);
            start += requests[i].Duration + settings.Timeout;
        }

        return confirmedCount != before;
    }

    void Update(bool reorder = true)
    {
        if (reorder && confirmedCount < requests.Count) ScheduleGuests();
        Confirm();
        Save();
    }

    void ScheduleGuests()
    {
        // Forecast the cost of the current and promised turns on copies.
        // Only actual playback changes the singer's long-term balance.
        var balances = new Dictionary<string, double>(history);
        var hasSung = new HashSet<string>(performed);

        void Charge(string? singer, double seconds)
        {
            if (singer == null) return;
            balances[singer] = balances.GetValueOrDefault(singer) + seconds;
            hasSung.Add(singer);
        }

        Charge(currentSinger, Math.Max(0, secondsUntilNext - settings.Timeout));
        foreach (var request in requests.Take(confirmedCount))
            Charge(request.Singer, request.Duration);

        // A singer's requests keep their relative order. Only the next one
        // competes for a slot. Host requests have no singer and stay put.
        var waiting = requests.Skip(confirmedCount)
            .Where(request => request.Singer != null)
            .GroupBy(request => request.Singer!)
            .ToDictionary(group => group.Key, group => new Queue<Request>(group));

        // First turns win. Then prefer lower balances, including a quarter
        // of the upcoming song. Break millisecond ties by request order.
        (bool HasSung, double CostMs, long RequestId) Priority(string singer)
        {
            var next = waiting[singer].Peek();
            double cost = balances.GetValueOrDefault(singer) + next.Duration / 4;
            return (hasSung.Contains(singer), Math.Round(1000 * cost), next.Id);
        }

        for (int i = confirmedCount; i < requests.Count; i++)
        {
            if (requests[i].Singer == null) continue;

            string singer = waiting.Keys.MinBy(Priority)!;
            requests[i] = waiting[singer].Dequeue();
            if (waiting[singer].Count == 0) waiting.Remove(singer);
            Charge(singer, requests[i].Duration);
        }
    }

    void Save() => Storage.Save("queue.json", requests.Select((r, i) =>
        new Saved(r.Id, r.Song.File, r.Name, r.Duration, i < confirmedCount)));
}
