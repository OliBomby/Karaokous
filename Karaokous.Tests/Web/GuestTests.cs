using System.Net;
using System.Text;
using System.Text.Json;
using Avalonia.Headless.XUnit;

namespace Karaokous.Tests;

/// <summary>Checks advertised addresses and the phone API against a temporary local server.</summary>
public sealed class GuestTests
{
    [Fact]
    public void DefaultsToPort8000()
    {
        Assert.Equal(8000, new Settings().Port);
    }

    [AvaloniaFact]
    public void GuestNoticeUsesTheSameAnchorAcrossThemes()
    {
        using var profile = new TestProfile();
        using var standard = new MenuTheme("default");
        using var green = new MenuTheme("dark-green");

        foreach (var endpoint in new[] { "192.0.2.1:8000", "127.0.0.1:8000" })
        {
            var address = new GuestAddress(endpoint, "");
            var expected = NoticeViewModel.Create(standard, 768, address);
            var actual = NoticeViewModel.Create(green, 768, address);

            Assert.Equal(expected.Offset.Left, actual.Offset.Left, 5);
            Assert.Equal(expected.Offset.Top, actual.Offset.Top, 5);
            Assert.Equal(expected.TextWidth, actual.TextWidth, 5);
        }
    }

    [Fact]
    public void PrefersAnAddressReachableOnTheLan()
    {
        const string local = "127.0.0.1:8000";
        var adapters = new[] { "127.0.0.1", "169.254.12.3", "::1", "192.168.1.23" }.Select(IPAddress.Parse);

        Assert.True(adapters.First(GuestAddress.IsLanAddress).ToString() == "192.168.1.23",
            "ignore a disconnected adapter before the Wi-Fi address");
        Assert.True(GuestAddress.For(new Settings()).Text == local, "local-only server stays on loopback");

        var lan = new GuestAddress("192.0.2.1:8001", "");

        Assert.True(lan.CanScan && lan.Text == "192.0.2.1:8001" && lan.Url == "http://192.0.2.1:8001",
            "show the actual port and encode a complete address");

        var proxy = new GuestAddress(local, " https://karaoke.example/room ");

        Assert.True(proxy.CanScan && proxy.Text == proxy.Url && proxy.Url == "https://karaoke.example/room",
            "an event address can point to a local listener");

        foreach (string url in new[] { "", "http://localhost:8000", "http://[::1]/", "bad url", "file:///songs" })
            Assert.True(!new GuestAddress(local, url).CanScan, $"text only for '{url}'");
    }

    [Fact]
    public async Task PhoneCanManageDuplicateRequests()
    {
        using var profile = new TestProfile();
        var song = profile.CreateSong(withAudio: true).Song;
        var library = profile.ScanLibrary();
        var root = profile.Songs;

        var settings = new Settings { Port = 0 };
        var q = new Playlist(settings);
        await using var app = Remote.Start(settings, library, q);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var address = GuestAddress.For(settings, client.BaseAddress.Port);
        Assert.NotEqual(0, client.BaseAddress.Port);
        Assert.Equal(client.BaseAddress, new Uri(address.Url));
        Assert.Equal(0, settings.Port);

        async Task<JsonElement> Get(string path) => JsonSerializer.Deserialize<JsonElement>(await client.GetStringAsync(path));

        async Task Post(string action, object data, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using var content = new StringContent(JsonSerializer.Serialize(data), Encoding.UTF8, "application/x-www-form-urlencoded");
            using var response = await client.PostAsync("/api/" + action, content);
            Assert.True(response.StatusCode == expected, $"{action} expected {expected}, got {response.StatusCode}");
        }

        var home = await client.GetStringAsync("/", TestContext.Current.CancellationToken);

        Assert.True(home.Contains("<title>Karaokous</title>"), "phone landing page title");
        Assert.True((await client.GetStringAsync("/search.js", TestContext.Current.CancellationToken)).Contains("typeahead"), "script alias");
        Assert.True((await Get("/api/language")).ValueKind == JsonValueKind.Object, "phone localization");
        Assert.True((await client.GetAsync("/settings.json", TestContext.Current.CancellationToken)).StatusCode == HttpStatusCode.NotFound, "profile outside web root");

        var songs = await Get("/api/getDataBase.json?sort=title");

        Assert.True(songs.GetArrayLength() == 4 && !songs.GetRawText().Contains(root), "library hides paths");
        await Post("search", new { query = "été" });
        await Post("add", new { ChartId = song.Id, RequestedBy = " " }, HttpStatusCode.BadRequest);
        await Post("add", new { ChartId = song.Id, RequestedBy = "A" });
        await Post("add", new { ChartId = song.Id, RequestedBy = "B" });

        var playlist = await Get("/api/getCurrentPlaylist.json");

        Assert.True(playlist[0].GetProperty("RequestedBy").GetString() == "A", "request identity");
        Assert.InRange(playlist[0].GetProperty("Duration").GetDouble(), 2.98, 3.02);

        var id = playlist[0].GetProperty("EntryId").GetInt64();

        await Post("setposition", new { songId = 0, entryId = id, position = 1 });
        await Post("remove", new { songId = 0, entryId = id }, HttpStatusCode.Conflict);
        await Post("remove", new { songId = 1, entryId = id });
        Assert.True(q.Snapshot().Single().Entry.Name == "B", "duplicate removal");
        await app.StopAsync(TestContext.Current.CancellationToken);
    }
}
