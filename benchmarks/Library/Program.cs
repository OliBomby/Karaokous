using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Karaokous;

System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
var profile = Directory.CreateTempSubdirectory("karaokous-benchmark-");
Storage.Home = profile.FullName;

try
{
    await LibraryBenchmark.Run(args.Single());
}
finally
{
    profile.Delete(true);
}

/// <summary>Measures scans, search and HTTP responses against a disposable library cache.</summary>
internal static class LibraryBenchmark
{
    static readonly string[] Queries = ["studio", "cafe", "東京", "River 000000", "no-match-xyz"];

    public static async Task Run(string directory)
    {
        if (!Directory.Exists(directory))
            throw new DirectoryNotFoundException(directory);

        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

        string[] roots = [Path.GetFullPath(directory)];
        var catalog = new Catalog();
        var settings = new Settings { Port = 0 };
        var browser = new SongBrowser(catalog, settings);

        Console.WriteLine("songs,operation,query,results,run,ms");

        for (int run = 1; run <= 3; run++)
        {
            Scan(force: true, run);
            Scan(force: false, run);
        }

        await using var server = Remote.Start(settings, catalog, new Playlist(settings));
        using var http = new HttpClient { BaseAddress = new Uri(server.Urls.Single()) };

        // Warm both paths once. Read the full response, but keep the test's
        // JSON validation outside the timed interval.
        for (int run = 0; run <= 11; run++)
        {
            foreach (string query in Queries)
            {
                browser.ClearSearchOrFilter();

                var watch = Stopwatch.StartNew();

                browser.Type(query);
                browser.Refresh();
                Log("desktop", query, browser.Count, run, watch.Elapsed);

                watch.Restart();

                using var response = await http.PostAsJsonAsync("/api/search", new { query });

                response.EnsureSuccessStatusCode();

                byte[] json = await response.Content.ReadAsByteArrayAsync();

                watch.Stop();

                using var matches = JsonDocument.Parse(json);
                int hits = matches.RootElement.GetArrayLength();

                if (hits != browser.Count)
                    throw new InvalidDataException($"Search mismatch for {query}");

                Log("http", query, hits, run, watch.Elapsed);
            }
        }

        void Scan(bool force, int run)
        {
            var watch = Stopwatch.StartNew();

            catalog.Scan(roots, force);
            watch.Stop();

            if (catalog.Songs.Length == 0)
                throw new InvalidDataException("Empty catalog");

            Log(force ? "rebuild" : "cached", "", catalog.Songs.Length, run, watch.Elapsed);
        }

        void Log(string operation, string query, int hits, int run, TimeSpan elapsed)
        {
            if (run > 0)
                Console.WriteLine($"{catalog.Songs.Length},{operation},{query},{hits},{run},{elapsed.TotalMilliseconds:F3}");
        }
    }
}
