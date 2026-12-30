using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Karaokous;

/// <summary>Attribution follows the selected chart across scans, including offline performances.</summary>
internal sealed record UnisonCredit(string VideoId, string? DisplayName, string? KeyId)
{
    const string CreditsFile = "unison-credits.json";

    [JsonIgnore] public Uri SongPage => new($"https://unison.betterlyrics.org/song/{Uri.EscapeDataString(VideoId)}");
    [JsonIgnore]
    public Uri? Profile => string.IsNullOrEmpty(KeyId) ? null :
        new($"https://unison.betterlyrics.org/curator/{Uri.EscapeDataString(KeyId)}");
    [JsonIgnore] public string Byline => string.IsNullOrEmpty(DisplayName) ? "" : $"submitted by {DisplayName}";

    public static UnisonCredit? For(string path) =>
        Storage.Load<Dictionary<string, UnisonCredit>>(CreditsFile).GetValueOrDefault(path);

    public void Save(string path)
    {
        var credits = Storage.Load<Dictionary<string, UnisonCredit>>(CreditsFile);
        credits[path] = this;
        Storage.Save(CreditsFile, credits);
    }
}

/// <summary>Search only by artist and title. The recording never leaves the host.</summary>
internal sealed class Unison(HttpClient client)
{
    public static readonly Unison Default = new(new HttpClient
    {
        BaseAddress = new Uri("https://unison.betterlyrics.org/"),
        Timeout = TimeSpan.FromSeconds(15),
        MaxResponseContentBufferSize = 4_000_000
    });

    internal record Candidate(long Id, string Artist, string Song, string Format, string SyncType);
    record Contributor(string? DisplayName, string? KeyId);
    record Version(string VideoId, string Format, string Lyrics, Contributor? Submitter);
    record Response<T>(bool Success, T? Data, string? Error) where T : class;

    internal record Preview(Chart Chart, string Text, string Format, UnisonCredit Credit)
    {
        public string Save(string recording)
        {
            string path = Path.ChangeExtension(recording, Format);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, Text);
                File.Move(temp, path); // Never replace a personal edit.
                try
                {
                    Credit.Save(path);
                }
                catch
                {
                    File.Delete(path);
                    throw;
                }
                return path;
            }
            finally
            {
                File.Delete(temp);
            }
        }
    }

    async Task<T> GetAsync<T>(string endpoint, CancellationToken token) where T : class
    {
        using var response = await client.GetAsync(endpoint, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<Response<T>>(token).ConfigureAwait(false);
        if (result is not { Success: true, Data: not null })
            throw new InvalidDataException(result?.Error ?? "Invalid Unison response");
        return result.Data;
    }

    public async Task<Candidate[]> SearchAsync(Song local, CancellationToken token)
    {
        string query = local.Artist == "Unknown artist" ? local.Title : $"{local.Artist} {local.Title}";
        var records = await GetAsync<Candidate[]>($"lyrics/search?q={Uri.EscapeDataString(query)}&limit=20", token)
            .ConfigureAwait(false);
        return records.Where(c => c.Id > 0 && c.Format is "ttml" or "lrc" && c.SyncType != "plain").ToArray();
    }

    public async Task<Preview> PreviewAsync(Candidate candidate, double duration, CancellationToken token)
    {
        var result = await GetAsync<Version>($"lyrics/{candidate.Id}", token).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(result.VideoId) || string.IsNullOrWhiteSpace(result.Lyrics))
            throw new InvalidDataException("Incomplete Unison response");

        var chart = result.Format switch
        {
            "ttml" => Ttml.Read(result.Lyrics, new()),
            "lrc" => Lrc.Read(result.Lyrics, new(), duration),
            _ => throw new InvalidDataException("Expected timed TTML or LRC")
        };
        if (chart.Parts.Length == 0)
            throw new InvalidDataException("No synchronized lines");

        var credit = new UnisonCredit(result.VideoId, result.Submitter?.DisplayName, result.Submitter?.KeyId);
        return new Preview(chart, result.Lyrics, result.Format, credit);
    }
}
