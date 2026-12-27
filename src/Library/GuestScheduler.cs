namespace Karaokous;

// One scheduler per playlist. Only actual singing time changes the balances.
// Forecasts can be repeated after any queue edit.
internal sealed class GuestScheduler
{
    readonly Dictionary<string, double> history = [];
    readonly HashSet<string> performed = [];

    public void RecordSingingTime(string singer, double elapsed, IEnumerable<Request> requests)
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

    // Keep host slots and the confirmed prefix in place. Only the remaining
    // guest requests compete for a new position.
    public void Arrange(List<Request> requests, int confirmedCount, string? currentSinger, double remainingSeconds)
    {
        var balances = new Dictionary<string, double>(history);
        var hasSung = new HashSet<string>(performed);

        void Charge(string? singer, double seconds)
        {
            if (singer == null) return;
            balances[singer] = balances.GetValueOrDefault(singer) + seconds;
            hasSung.Add(singer);
        }

        Charge(currentSinger, remainingSeconds);
        foreach (var request in requests.Take(confirmedCount))
            Charge(request.Singer, request.Duration);

        // A singer's requests keep their relative order. Only the next one
        // competes for a slot.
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

    // A turn starting exactly at the horizon is included. The final option
    // in the settings menu (61) promises every turn, however long the wait.
    public static int CountConfirmed(IReadOnlyList<Request> requests, double secondsUntilNext,
        int timeout, int horizonMinutes)
    {
        if (horizonMinutes <= 0) return 0;
        if (horizonMinutes > 60) return requests.Count;

        double start = secondsUntilNext;
        int count = 0;
        foreach (var request in requests)
        {
            if (start > horizonMinutes * 60) break;
            count++;
            start += request.Duration + timeout;
        }
        return count;
    }
}
