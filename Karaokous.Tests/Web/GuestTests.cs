using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Karaokous.Tests;

/// <summary>Checks advertised addresses and the phone API against a temporary local server.</summary>
public sealed class GuestTests
{
    [Fact]
    public void NewProfilesKeepTheDesktopServerOffUntilRequested()
    {
        using var profile = new TestProfile();
        Settings Launch(params string[] args)
        {
            var program = new Karaokous.Program(args);
            Assert.True(program.ReadArguments());
            return program.ConfigureLibrary();
        }

        var defaults = Launch();
        Assert.False(defaults.Lan);
        Assert.Equal(0, defaults.Port);
        Assert.Empty(defaults.Url);
        Assert.Equal(8000, Launch("--local").Port);
        Assert.Equal(8000, Launch("--lan").Port);
        Assert.True(Launch("--lan").Lan);
        Assert.Equal(8000, Launch("--server-only").Port);
        Assert.Equal(0, Launch("--port", "0", "--lan").Port);
        Assert.Equal(0, Launch("--server-only", "--port", "0").Port);
        new Settings { Port = 8123, Lan = true }.Save();
        Assert.Equal(8123, Launch().Port);
        Assert.True(Launch().Lan);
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

    [AvaloniaFact]
    public void GuestNoticeShowsTheFullPublicAddressAcrossThemes()
    {
        using var profile = new TestProfile();
        const string url = "https://kinjin-karaoke.headsetruler.com/";
        var address = new GuestAddress("192.0.2.1:8000", url);
        foreach (string name in Assets.Themes())
        {
            using var theme = new MenuTheme(name);
            var notice = NoticeViewModel.Create(theme, 768, address);
            Assert.Equal("using: " + url, notice.Link);
            Assert.NotNull(notice.Code);
            var ink = theme.Label("intro_webserver_notice", notice.Link);
            Assert.True(ink.Advance * notice.LineHeight / ink.Height <= notice.TextWidth + .01);
        }
    }

    [AvaloniaFact]
    public void LongGuestAddressesKeepTheNoticeReadable()
    {
        using var profile = new TestProfile();
        using var theme = new MenuTheme("default");
        const string endpoint = "192.0.2.1:8000";
        var lan = NoticeViewModel.Create(theme, 768, new GuestAddress(endpoint, ""));
        Assert.Equal("using: " + endpoint, lan.Link);

        var address = new GuestAddress(endpoint, "https://sing.example.org/rooms/" + new string('a', 150));
        var notice = NoticeViewModel.Create(theme, 768, address);
        Assert.NotNull(notice.Code);
        Assert.StartsWith("using: https://sing.example.org/", notice.Link);
        Assert.EndsWith("...", notice.Link);
        Assert.InRange(notice.LineHeight, .5 * lan.LineHeight, lan.LineHeight);
    }

    [AvaloniaFact]
    public async Task EditGuestAddressInGameWithoutChangingTheListener()
    {
        using var profile = new TestProfile();
        using var port = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        port.Start();
        var settings = new Settings { Port = ((IPEndPoint)port.LocalEndpoint).Port, Lan = false, Normalize = false };
        port.Stop();
        using var host = DesktopHost.Create(settings);
        var desktop = host.Services.GetRequiredService<Desktop>();
        var guests = host.Services.GetRequiredService<GuestServer>();
        var window = host.Services.GetRequiredService<MainWindow>();
        await desktop.OpenAsync(openBrowser: false, play: null);
        window.Show();
        var original = Assert.IsType<GuestAddress>(guests.Address);

        void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPress(key, modifiers, PhysicalKey.None, null);
            window.KeyRelease(key, modifiers, PhysicalKey.None, null);
            Dispatcher.UIThread.RunJobs();
        }

        try
        {
            Press(Key.Down);
            Press(Key.Down);
            Press(Key.Enter);
            Press(Key.Enter);
            var menu = Assert.IsType<SettingsViewModel>(desktop.Current.Value);
            for (int i = 0; i < 15 && !menu.Rows.Any(r => r.Selected && r.Title == "Webserver access"); i++)
                Press(Key.Down);
            Assert.Equal("Webserver access", Assert.Single(menu.Rows, r => r.Selected).Title);
            Press(Key.Down);
            Assert.Equal("Webserver address", Assert.Single(menu.Rows, r => r.Selected).Title);

            Press(Key.Enter);
            var input = Assert.Single(window.GetVisualDescendants().OfType<TextBox>());
            Assert.True(input.IsFocused);
            window.KeyTextInput("file:///bad");
            Press(Key.Enter);
            Assert.True(menu.EditingField);
            Assert.Equal("", settings.Url);
            Press(Key.Escape);
            Assert.False(menu.EditingField);

            Press(Key.Enter);
            window.KeyTextInput("https://karaoke.example/room");
            Press(Key.Enter);
            Assert.False(menu.EditingField);
            Assert.Equal("https://karaoke.example/room", guests.Address!.Url);
            Assert.Equal(guests.Address.Url, Storage.Load<Settings>("settings.json").Url);
            Assert.True(guests.Address.CanScan);
            Assert.Equal(GuestAccess.Local, guests.Access);

            Press(Key.Enter);
            window.KeyTextInput("192.0.2.1:8080");
            Press(Key.Enter);
            Assert.Equal("http://192.0.2.1:8080", guests.Address.Url);
            Press(Key.Enter);
            Press(Key.Back);
            Press(Key.Enter);
            Assert.Equal(original.Url, guests.Address.Url);
            Assert.Equal("", Storage.Load<Settings>("settings.json").Url);

            Press(Key.Up);
            Assert.Equal("Webserver access", Assert.Single(menu.Rows, r => r.Selected).Title);
            Press(Key.R, RawInputModifiers.Control);
            Assert.Equal(GuestAccess.Off, guests.Access);
            Assert.Null(guests.Address);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void PrefersAnAddressReachableOnTheLan()
    {
        const string local = "127.0.0.1:8000";
        var adapters = new[] { "127.0.0.1", "169.254.12.3", "::1", "192.168.1.23" }.Select(IPAddress.Parse);

        Assert.True(adapters.First(GuestAddress.IsLanAddress).ToString() == "192.168.1.23",
            "ignore a disconnected adapter before the Wi-Fi address");
        Assert.Equal(local, GuestAddress.For(new Settings { Port = 8000, Lan = false }).Text);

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
    public async Task DatabaseAndSearchPageAfterSortingAndFiltering()
    {
        using var profile = new TestProfile();
        File.WriteAllBytes(profile.Audio, []);
        for (int i = 0; i < 116; i++)
        {
            string title = i % 2 == 0 ? "Été" : "Winter";
            File.WriteAllText(Path.Combine(profile.Songs, $"{i}.txt"), $"""
                #TITLE:{title} {115 - i:000}
                #ARTIST:Band {i:000}
                #AUDIO:back.ogg
                #BPM:120
                : 0 4 3 Test
                E
                """);
        }

        var token = TestContext.Current.CancellationToken;
        var catalog = new Catalog();
        catalog.Scan([profile.Songs], token: token);
        var settings = new Settings { Port = 0, Lan = false };
        await using var app = Remote.Start(settings, catalog, new Playlist(settings));
        using var phone = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        const string url = "/api/getDataBase.json?sort=title&order=descending";

        var ids = new List<long>();
        for (int page = 1; page <= 3; page++)
        {
            var data = await phone.GetFromJsonAsync<JsonElement>($"{url}&page={page}", token);
            Assert.Equal(116, data.GetProperty("total").GetInt32());
            Assert.Equal(3, data.GetProperty("pages").GetInt32());
            Assert.Equal(page, data.GetProperty("page").GetInt32());
            Assert.False(data.GetProperty("hasRemote").GetBoolean());
            var rows = data.GetProperty("songs");
            Assert.Equal(page == 3 ? 16 : 50, rows.GetArrayLength());
            ids.AddRange(rows.EnumerateArray().Select(s => s.GetProperty("ChartId").GetInt64()));
        }
        Assert.Equal(catalog.Songs.OrderByDescending(s => s.Title).Select(s => s.Id), ids);

        async Task<JsonElement> Search(string query, int page)
        {
            using var response = await phone.PostAsJsonAsync("/api/search", new { query, page }, token);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>(token);
        }

        var matches = await Search("ete", 2);
        Assert.Equal(58, matches.GetProperty("total").GetInt32());
        Assert.Equal(8, matches.GetProperty("songs").GetArrayLength());
        Assert.Equal("Band 100", matches.GetProperty("songs")[0].GetProperty("Artist").GetString());
        var keywords = await Search("  ete  BAND ", 2);
        Assert.Equal(58, keywords.GetProperty("total").GetInt32());
        Assert.Equal("Band 100", keywords.GetProperty("songs")[0].GetProperty("Artist").GetString());
        Assert.Equal(3, (await Search("", int.MaxValue)).GetProperty("page").GetInt32());
        Assert.Equal(0, (await Search("missing song", 1)).GetProperty("songs").GetArrayLength());
        using var invalid = await phone.GetAsync(url + "&page=0", token);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var badPage = await phone.PostAsJsonAsync("/api/search", new { query = "", page = -1 }, token);
        Assert.Equal(HttpStatusCode.BadRequest, badPage.StatusCode);
        using var suggestions = await phone.PostAsJsonAsync("/api/suggest", new { query = "Band" }, token);
        var hits = await suggestions.Content.ReadFromJsonAsync<JsonElement[]>(token);
        Assert.Equal(10, hits!.Length);
        Assert.Equal(catalog.Songs[0].Id, hits[0].GetProperty("ChartId").GetInt64());
        Assert.DoesNotContain(profile.Songs, hits[0].GetRawText());
    }

    [Fact]
    public async Task PhoneCanManageDuplicateRequests()
    {
        using var profile = new TestProfile();
        var song = profile.CreateSong(withAudio: true).Song;
        var library = profile.ScanLibrary();
        var root = profile.Songs;

        var settings = new Settings { Port = 0, Lan = false };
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
