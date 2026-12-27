namespace Karaoke;

internal sealed record Request(long Id, Song Song, string? Name, double Duration)
{
    public string? Singer => Name?.Trim().ToUpperInvariant();
}

internal sealed record Upcoming(Request Entry, double StartsIn, bool Confirmed);

internal sealed class Playlist(Settings settings)
{
    record Saved(long Id, string File, string? Name, double Duration, bool Confirmed);

    readonly Lock gate = new();
    readonly List<Request> requests = [];
    readonly Dictionary<string, double> history = [];
    readonly HashSet<string> performed = [];
    long nextId;
    int confirmed;
    string? current;
    double remaining;

    public void Restore(Song[] library)
    {
        var index = library.ToDictionary(s => s.File);
        lock (gate)
        {
            foreach (var row in Storage.Load<List<Saved>>("queue.json"))
            {
                if (!index.TryGetValue(row.File, out var song)) continue;
                requests.Add(new(row.Id, song, row.Name, row.Duration));
                if (row.Confirmed) confirmed++;
                nextId = Math.Max(nextId, row.Id);
            }
        }
    }

    public Upcoming[] Snapshot()
    {
        lock (gate)
        {
            double start = remaining;
            var rows = new Upcoming[requests.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                rows[i] = new(requests[i], start, i < confirmed);
                start += requests[i].Duration + settings.Timeout;
            }
            return rows;
        }
    }

    public int Count { get { lock (gate) return requests.Count; } }

    public void Add(Song song, double duration, string? name = null)
    {
        lock (gate)
        {
            var entry = new Request(++nextId, song, name?.Trim(), duration >= 1 ? duration : 180);
            if (name == null) requests.Insert(confirmed++, entry);
            else requests.Add(entry);
            Update();
        }
    }

    // IDs disambiguate duplicate songs after another phone moves a request.
    public Request? Edit(int index, long? id, int? destination = null)
    {
        lock (gate)
        {
            if (index < 0 || index >= requests.Count || destination < 0 || destination >= requests.Count) return null;
            var entry = requests[index];
            if (id != null && id != entry.Id) return null;
            requests.RemoveAt(index);
            if (destination is int target) requests.Insert(target, entry);
            else if (index < confirmed) confirmed--;
            Update(reorder: destination == null);
            return entry;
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
                if (index < confirmed) confirmed--;
            }
            current = entry?.Singer;
            remaining = duration + settings.Timeout;
            Update();
            return true;
        }
    }

    public void Progress(double left, double elapsed)
    {
        lock (gate)
        {
            remaining = left + settings.Timeout;
            if (current != null && elapsed > 0)
            {
                // Charge actual playback only. Seeking past a verse costs nothing.
                var singers = requests.Select(r => r.Singer).OfType<string>().Append(current).Distinct().ToArray();
                foreach (var s in singers) history[s] = history.GetValueOrDefault(s) - elapsed / singers.Length;
                history[current] += elapsed;
                performed.Add(current);
            }
            if (Confirm()) Save();
        }
    }

    public void Finish()
    {
        lock (gate)
        {
            current = null;
            remaining = 0;
            Update();
        }
    }

    bool Confirm()
    {
        int before = confirmed;
        double start = remaining;
        for (int i = 0; i < requests.Count && settings.Horizon > 0; i++)
        {
            if (settings.Horizon <= 60 && start > settings.Horizon * 60) break;
            confirmed = Math.Max(confirmed, i + 1);
            start += requests[i].Duration + settings.Timeout;
        }
        return confirmed != before;
    }

    void Update(bool reorder = true)
    {
        if (reorder && confirmed < requests.Count)
        {
            // Forecast using private balances. Only Progress changes history.
            var balances = new Dictionary<string, double>(history);
            var sang = new HashSet<string>(performed);
            void Charge(string? singer, double seconds)
            {
                if (singer == null) return;
                balances[singer] = balances.GetValueOrDefault(singer) + seconds;
                sang.Add(singer);
            }

            Charge(current, Math.Max(0, remaining - settings.Timeout));
            foreach (var song in requests.Take(confirmed)) Charge(song.Singer, song.Duration);
            var lines = requests.Skip(confirmed).Where(e => e.Singer != null)
                .GroupBy(e => e.Singer!).ToDictionary(g => g.Key, g => new Queue<Request>(g));
            (bool AlreadySang, double Cost, long TieBreaker) Priority(string singer)
            {
                var next = lines[singer].Peek();
                var cost = balances.GetValueOrDefault(singer) + next.Duration / 4;
                return (sang.Contains(singer), Math.Round(1000 * cost), next.Id);
            }

            for (int i = confirmed; i < requests.Count; i++)
            {
                if (requests[i].Singer == null) continue;
                var name = lines.Keys.MinBy(Priority)!;
                requests[i] = lines[name].Dequeue();
                if (lines[name].Count == 0) lines.Remove(name);
                Charge(name, requests[i].Duration);
            }
        }
        Confirm();
        Save();
    }

    void Save() => Storage.Save("queue.json", requests.Select((r, i) =>
        new Saved(r.Id, r.Song.File, r.Name, r.Duration, i < confirmed)));
}
