using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Microsoft.Extensions.DependencyInjection;

namespace Karaokous.Tests;

/// <summary>Checks how catalog updates and cache cleanup affect local songs and queued requests.</summary>
public sealed class RepositoryTests
{
    [Fact]
    public async Task QueuedRecordingFollowsTheCurrentManifestButNeverChangesSongIdentity()
    {
        using var profile = new TestProfile();
        profile.CreateSong(withAudio: true);
        var settings = new Settings { Normalize = false };
        settings.Repositories.Connect("kara.moe");
        var source = Assert.Single(settings.Repositories.Sources);
        var token = TestContext.Current.CancellationToken;
        var server = new MugenServer(File.ReadAllBytes(profile.Audio), WithId(Kid));
        using var client = new HttpClient(server);
        var store = new RepositoryStore(settings.Repositories, client);
        await store.UpdateAsync(source, token);
        var catalog = new Catalog(settings);
        string file = Path.Combine(source.Root, "karaokes", "sample.kara.json");
        File.WriteAllText(file, WithId(Kid));
        catalog.Scan([], token: token);
        var old = Assert.Single(catalog.Songs);
        Directory.CreateDirectory(source.MediaFolder);
        File.Copy(profile.Audio, old.Audio);
        var queue = new Playlist(settings);
        queue.Add(old, 3, "Guest");
        var request = Assert.Single(queue.Snapshot()).Entry;
        await using var downloads = new MediaDownloads(store, queue, settings);

        await store.UpdateAsync(source, token);
        catalog.Scan([], token: token);
        var current = Assert.Single(catalog.Songs);
        Assert.Same(current, catalog.ForPlayback(old.File, request.Song));
        Assert.False(downloads.IsReady(current));
        server.AllowDownload.SetResult();
        Assert.True(await downloads.PrepareAsync(current));
        Assert.Equal(MugenServer.MediaUrl, server.Requests.Last());
        var choice = new SongSelection(current.File, request with { Song = current });
        Assert.Equal(current.Audio, choice.Song.Audio);
        Assert.Equal(request.Id, choice.Request!.Id);

        File.WriteAllText(old.File, WithId(Guid.NewGuid().ToString()));
        catalog.Scan([], force: true, token: token);
        Assert.Null(catalog.ForPlayback(old.File, request.Song));
        var restored = new Playlist(settings);
        await catalog.LoadAsync([], restored, token);
        Assert.Empty(restored.Snapshot());
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClearCacheIncludesHiddenAndRemovedSongsAndKeepsQueuedRecordings(bool enabled)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Normalize = false, Folders = [] };
        settings.Repositories.Connect("kara.moe");
        var source = Assert.Single(settings.Repositories.Sources);
        var token = TestContext.Current.CancellationToken;
        using var client = new HttpClient(new MugenServer([], WithId(Kid)));
        using var host = DesktopHost.Create(settings, client);
        var store = host.Services.GetRequiredService<RepositoryStore>();
        var catalog = host.Services.GetRequiredService<Catalog>();
        var jobs = host.Services.GetRequiredService<BackgroundJobs>();
        await store.UpdateAsync(source, token);
        catalog.Scan([], token: token);
        var hidden = Assert.Single(catalog.Songs);
        Directory.CreateDirectory(source.MediaFolder);
        var queued = hidden with
        {
            File = Path.Combine(source.Root, "karaokes", "waiting.kara.json"),
            MugenId = Guid.NewGuid(),
            Audio = Path.Combine(source.MediaFolder, "waiting.ogg")
        };
        var mix = Mugen.OffVocal(queued);
        // An update has renamed the recording while its mix is still queued.
        string next = Path.Combine(source.MediaFolder, "updated.ogg");
        File.WriteAllText(queued.File, WithId(queued.MugenId.Value.ToString()).Replace("back.ogg", "updated.ogg"));
        string[] files = [hidden.Audio, AudioTracks.OffVocalPath(hidden.Audio), queued.Audio, mix.Audio,
            next, AudioTracks.OffVocalPath(next), Path.Combine(source.MediaFolder, "orphan.ogg")];
        foreach (string file in files)
            File.WriteAllBytes(file, [1]);
        settings.Repositories.Collection = "Other";
        source.Enabled = enabled;
        await jobs.StartAsync(token);
        try
        {
            await jobs.InitialLoad;
            Assert.Empty(catalog.Songs);
            host.Services.GetRequiredService<Playlist>().Add(mix, 3);
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            jobs.LibraryChanged += () => changed.TrySetResult();
            jobs.ClearRecordings(source);
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            Assert.True(mix.Available);
            Assert.False(File.Exists(hidden.Audio));
            Assert.Equal(enabled, File.Exists(next));
            Assert.Equal(enabled, File.Exists(AudioTracks.OffVocalPath(next)));
            Assert.Equal(enabled ? 4 : 2, store.UsedBytes());
        }
        finally
        {
            await jobs.StopAsync(token);
        }
    }

    const string Manifest = """
        {
          "header": {"version":4},
          "medias":[
            {"filename":"skip.mp4"},
            {"default":true,"filename":"back.ogg","duration":3,
             "lyrics":[{"filename":"skip.ass"},{"default":true,"filename":"sample.ass"}]}
          ],
          "data":{"titles":{"eng":"Test","fra":"Essai"},"titles_default_language":"fra",
                  "tags":{"singers":["artist"],"collections":["theme"]}}
        }
        """;
    const string Subtitle = """
        [Events]
        Dialogue: 0,0:00:00.50,0:00:01.80,Default,,0,0,0,,{\k100}Cue
        """;

    const string Kid = "ae45977d-17b9-4246-872d-446ba8be8827";

    static string WithId(string id) => Manifest.Replace("\"data\":{", $"\"data\":{{\"kid\":\"{id}\",");

    static string WriteLocalChart(TestProfile profile, string manifest)
    {
        string file = Path.Combine(profile.Songs, "local.kara.json");
        File.WriteAllText(file, manifest);
        File.WriteAllText(Path.Combine(profile.Songs, "sample.ass"), Subtitle.Replace("Cue", "Local"));
        return file;
    }

    [Fact]
    public async Task MatchingMugenIdUsesLocalChartForBrowsingAndGuestRequests()
    {
        using var profile = new TestProfile();
        profile.CreateSong(withAudio: true);
        File.Delete(profile.Main);
        var token = TestContext.Current.CancellationToken;
        var settings = new Settings { Normalize = false, Port = 0 };
        settings.Repositories.Connect("kara.moe");
        var source = Assert.Single(settings.Repositories.Sources);
        var server = new MugenServer([], WithId(Kid));
        using var client = new HttpClient(server);
        var store = new RepositoryStore(settings.Repositories, client);
        await store.UpdateAsync(source, token);
        var catalog = new Catalog(settings);
        catalog.Scan([], token: token);
        var original = Assert.Single(catalog.Songs);
        new Playlist(settings).Add(original, "First guest");

        // The local manifest and recording have different names and the lyrics differ.
        string path = WriteLocalChart(profile, WithId(Kid.ToUpperInvariant()));
        var queue = new Playlist(settings);
        await using var downloads = new MediaDownloads(store, queue, settings);
        downloads.Start();
        await catalog.LoadAsync([profile.Songs], queue, token);
        var local = Assert.Single(catalog.Songs);
        Assert.Equal(path, local.File);
        Assert.Equal(profile.Audio, local.Audio);
        Assert.False(local.IsRemote);
        Assert.Same(local, catalog.ForPlayback(original.File, original));
        Assert.True(catalog.HasRemoteSongs);
        foreach (var filter in Enum.GetValues<SongSource>())
            Assert.Same(local, Assert.Single(catalog.ForSource(filter)));
        var request = Assert.Single(queue.Snapshot()).Entry;
        Assert.Same(local, request.Song);
        var choice = new SongSelection(request.Song.File, request);
        Assert.Equal("Local", choice.Chart.Parts[0].Lines[0].Notes[0].Text);
        Assert.Equal(profile.Audio, choice.Song.Audio);

        await using var app = Remote.Start(settings, catalog, queue);
        using var phone = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var listing = await phone.GetFromJsonAsync<JsonElement[]>("/api/getDataBase.json?source=remote", token);
        var id = Assert.Single(listing!).GetProperty("ChartId").GetInt64();
        using var response = await phone.PostAsJsonAsync("/api/add",
            new { ChartId = id, RequestedBy = "Next guest" }, JsonSerializerOptions.Default, token);
        response.EnsureSuccessStatusCode();
        Assert.Equal(2, queue.Count);
        Assert.All(queue.Snapshot(), row => Assert.Same(local, row.Entry.Song));
        Assert.True(await downloads.PrepareAsync(local));
        Assert.False(downloads.Busy);
        Assert.Equal([source.Catalog], server.Requests);
        Assert.Equal(0, store.UsedBytes());

        settings.Repositories.Offline = true;
        catalog.Scan([profile.Songs], token: token);
        Assert.Equal(local, Assert.Single(catalog.ForSource(SongSource.Remote)));
    }

    [Fact]
    public async Task MugenMatchIsRecomputedAfterCacheUpgradeAndWhenLocalMediaDisappears()
    {
        using var profile = new TestProfile();
        profile.CreateSong(withAudio: true);
        File.Delete(profile.Main);
        var token = TestContext.Current.CancellationToken;
        var settings = new Settings();
        settings.Repositories.Connect("kara.moe");
        var source = Assert.Single(settings.Repositories.Sources);
        var server = new MugenServer(File.ReadAllBytes(profile.Audio), WithId(Kid));
        using var client = new HttpClient(server);
        var store = new RepositoryStore(settings.Repositories, client);
        await store.UpdateAsync(source, token);
        string path = WriteLocalChart(profile, WithId(Kid));
        var catalog = new Catalog(settings);
        catalog.Scan([profile.Songs], token: token);
        var cache = Storage.Load<Dictionary<string, JsonNode>>("catalog.json");
        Assert.Equal(2, cache.Count);
        foreach (var item in cache.Values)
        {
            item["Version"] = 9;
            item["Song"]!.AsObject().Remove("MugenId");
        }
        Storage.Save("catalog.json", cache);
        catalog.Scan([profile.Songs], token: token);
        var local = Assert.Single(catalog.Songs);
        Assert.Equal(path, local.File);
        new Playlist(settings).Add(local, "Guest");

        File.Delete(profile.Audio);
        Assert.True(catalog.ForPlayback(path, local)!.IsRemote);
        var restored = new Playlist(settings);
        await catalog.LoadAsync([profile.Songs], restored, token);
        var remote = Assert.Single(catalog.Songs);
        Assert.Same(remote, Assert.Single(restored.Snapshot()).Entry.Song);
        Assert.True(remote.IsRemote);
        Assert.False(remote.Available);
        server.AllowDownload.SetResult();
        await store.PrepareAsync(remote, token);
        Assert.Equal([source.Catalog, MugenServer.MediaUrl], server.Requests);
        Assert.True(remote.Available);

        File.Copy(remote.Audio, profile.Audio);
        catalog.Scan([profile.Songs], token: token);
        Assert.Equal(path, Assert.Single(catalog.Songs).File);
        Assert.Equal(path, Assert.Single(catalog.ForSource(SongSource.LocalCached)).File);
        catalog.Scan([], token: token);
        Assert.Equal(remote, Assert.Single(catalog.Songs));
    }

    [AvaloniaFact]
    public async Task LocalMatchKeepsCachedMixSeparateAndCacheClearingOnlyDeletesRepositoryFiles()
    {
        using var profile = new TestProfile();
        var token = TestContext.Current.CancellationToken;
        var settings = new Settings { Folders = [profile.Songs], Normalize = false };
        settings.Repositories.Connect("kara.moe");
        var source = Assert.Single(settings.Repositories.Sources);
        using var client = new HttpClient(new MugenServer([], WithId(Kid)));
        using var host = DesktopHost.Create(settings, client);
        var jobs = host.Services.GetRequiredService<BackgroundJobs>();
        var catalog = host.Services.GetRequiredService<Catalog>();
        await host.Services.GetRequiredService<RepositoryStore>().UpdateAsync(source, token);
        catalog.Scan([], token: token);
        var original = Assert.Single(catalog.Songs);
        Directory.CreateDirectory(source.MediaFolder);
        File.WriteAllBytes(original.Audio, []);
        var mix = Mugen.OffVocal(original);
        File.WriteAllBytes(mix.Audio, []);
        string path = WriteLocalChart(profile, WithId(Kid));
        File.WriteAllBytes(profile.Audio, []);
        await jobs.StartAsync(token);
        try
        {
            await jobs.InitialLoad;
            var local = Assert.Single(catalog.ForSource(SongSource.Local));
            Assert.Equal(path, local.File);
            Assert.Equal([local, mix], catalog.Songs);
            Assert.Equal([local, mix], catalog.ForSource(SongSource.Remote));
            Assert.Equal([local, mix], catalog.ForSource(SongSource.LocalCached));
            Assert.Equal(mix, catalog.ForPlayback(mix.File, mix));
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            jobs.LibraryChanged += () => changed.TrySetResult();
            jobs.ClearRecordings(source);
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            Assert.Empty(Directory.GetFiles(source.MediaFolder));
            Assert.True(File.Exists(profile.Audio));
            Assert.Equal(local, Assert.Single(catalog.Songs));
        }
        finally
        {
            await jobs.StopAsync(token);
        }
    }

    [Theory]
    [InlineData(Kid, "7997da7a-f14a-4bdb-bbc9-ff3bab9147d0")]
    [InlineData(null, null)]
    [InlineData("invalid", "invalid")]
    [InlineData("00000000-0000-0000-0000-000000000000", "00000000-0000-0000-0000-000000000000")]
    public async Task UnrelatedOrMissingMugenIdsKeepBothCharts(string? localId, string? remoteId)
    {
        using var profile = new TestProfile();
        var token = TestContext.Current.CancellationToken;
        var settings = new Settings();
        settings.Repositories.Connect("kara.moe");
        var source = Assert.Single(settings.Repositories.Sources);
        using var client = new HttpClient(new MugenServer([], remoteId == null ? Manifest : WithId(remoteId)));
        await new RepositoryStore(settings.Repositories, client).UpdateAsync(source, token);
        WriteLocalChart(profile, localId == null ? Manifest : WithId(localId));
        File.WriteAllBytes(profile.Audio, []);
        var catalog = new Catalog(settings);
        catalog.Scan([profile.Songs], token: token);
        Assert.Equal(2, catalog.Songs.Length);
        Assert.True(Assert.Single(catalog.ForSource(SongSource.Remote)).IsRemote);
        Assert.Single(catalog.ForSource(SongSource.Local));
    }

    [Fact]
    public void RefreshReusesVoiceCountsOnlyForUnchangedLyricsAndAlwaysUpdatesMetadata()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        settings.Repositories.Connect("kara.moe");
        var source = Assert.Single(settings.Repositories.Sources);
        string folder = Directory.CreateDirectory(Path.Combine(source.Root, "karaokes")).FullName;
        string file = Path.Combine(folder, "sample.kara.json");
        string lyrics = Path.Combine(Directory.CreateDirectory(Path.Combine(source.Root, "lyrics")).FullName, "sample.ass");
        File.WriteAllText(file, Manifest);
        File.WriteAllText(lyrics, Subtitle);
        var catalog = new Catalog(settings);
        Song Scan(bool force = false)
        {
            catalog.Scan([], force, TestContext.Current.CancellationToken);
            return Assert.Single(catalog.Songs);
        }

        Assert.Equal(1, Scan().Voices);
        // A sentinel distinguishes cache reuse from a second successful parse.
        var cache = Storage.Load<Dictionary<string, JsonNode>>("catalog.json");
        cache[file]["Song"]!["Voices"] = 3;
        Storage.Save("catalog.json", cache);
        File.WriteAllText(file, Manifest.Replace("Essai", "Updated"));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-1));
        var updated = Scan();
        Assert.Equal("Updated", updated.Title);
        Assert.Equal(3, updated.Voices);
        Assert.Equal(1, Scan(force: true).Voices);

        // An archive can replace the lyrics and preserve the original file timestamp.
        var stamp = File.GetLastWriteTimeUtc(lyrics);
        File.AppendAllText(lyrics, "\nDialogue: 0,0:00:02.00,0:00:03.00,Default,Reply,0,0,0,,Next");
        File.SetLastWriteTimeUtc(lyrics, stamp);
        Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddDays(-2));
        Assert.Equal(2, Scan().Voices);
    }

    [Fact]
    public void AdjacentMugenManifestTakesPriorityAndCannotEscapeTheLibrary()
    {
        using var profile = new TestProfile();
        var path = Path.Combine(profile.Songs, "sample.kara.json");
        File.WriteAllText(path, Manifest);
        File.WriteAllText(Path.Combine(profile.Songs, "sample.ass"), Subtitle);
        File.WriteAllBytes(profile.Audio, []);
        var catalog = new Catalog();
        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        Assert.Equal(path, Assert.Single(catalog.Songs).File);
        var (song, chart) = Charts.Read(path);
        Assert.False(song.IsRemote);
        Assert.Equal("Essai", song.Title);
        Assert.Equal(1.5, chart.Parts[0].Lines[0].End);

        File.WriteAllText(path, Manifest.Replace("back.ogg", "../back.ogg"));
        Assert.Throws<InvalidDataException>(() => Charts.Read(path));
    }

    [Fact]
    public void LocalBundleResolvesAnExportedSubtitleBySongNameWithoutDuplicatingIt()
    {
        using var profile = new TestProfile();
        string path = Path.Combine(profile.Songs, "Studio - Essai.karabundle.json");
        string manifest = Manifest.Replace("\"data\":{", "\"data\":{\"songname\":\"Long name\",");
        File.WriteAllText(path, manifest);
        File.WriteAllText(Path.Combine(profile.Songs, "Long name.ass"), Subtitle);
        File.WriteAllBytes(profile.Audio, []);
        var catalog = new Catalog();
        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);

        var song = Assert.Single(catalog.Songs);
        Assert.Equal(("Studio", "Essai", profile.Audio), (song.Artist, song.Title, song.Audio));
        Assert.Equal(path, song.File);
        Assert.Equal(song, Charts.Read(path).Song);

        File.WriteAllText(path, manifest.Replace("Long name", "../elsewhere"));
        Assert.Throws<InvalidDataException>(() => Charts.Read(path));
    }

    [Fact]
    public void NamedTagsMatchTheFullIdEvenWhenTwoNamesShareAPrefix()
    {
        using var profile = new TestProfile();
        const string first = "072da98b-4893-439f-81e4-7d3f322b48bc";
        const string second = "072da98b-1111-2222-3333-444444444444";
        const string group = "735de14b-9be5-49b2-bd0a-351950a75935";
        string folder = Directory.CreateDirectory(Path.Combine(profile.Songs, "tags")).FullName;
        File.WriteAllText(Path.Combine(folder, "- Hei Lu Yuan -.072da98b.tag.json"),
            JsonSerializer.Serialize(new { tag = new { name = "Fallback", tid = first, i18n = new { eng = "- Hēi Lù Yuán -" } } }));
        File.WriteAllText(Path.Combine(folder, "A.very.long.name.with.periods.for.another.singer.072DA98B.tag.json"),
            JsonSerializer.Serialize(new { tag = new { name = "Another", tid = second } }));
        File.WriteAllText(Path.Combine(folder, $"Group.{group}.tag.json"), """{"tag":{"name":"Full ID"}}""");
        File.WriteAllText(Path.Combine(profile.Songs, "sample.ass"), Subtitle);
        File.WriteAllBytes(profile.Audio, []);
        string path = Path.Combine(profile.Songs, "sample.kara.json");
        File.WriteAllText(path, Manifest.Replace("artist", $"{first}\",\"{second}").Replace("theme", group));

        var catalog = new Catalog();
        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        var song = Assert.Single(catalog.Songs);
        Assert.Equal("- Hēi Lù Yuán -, Another", song.Artist);
        Assert.Equal("Full ID", song.Collection);
        Assert.Equal(song.Artist, Charts.Read(path).Song.Artist);

        File.WriteAllText(path, Manifest.Replace("artist", "072da98b-1111-2222-3333-555555555555"));
        Assert.Equal("Unknown artist", Charts.Read(path).Song.Artist);

        // Selection only needs the current subtitles. An explicit reload also reads edited tags.
        var choice = new SongSelection(path, null, selected: song);
        Assert.Equal(song.Artist, choice.Song.Artist);
        choice.Reload();
        Assert.Equal("Unknown artist", choice.Song.Artist);
    }

    [AvaloniaFact]
    public async Task DesktopAndGuestFiltersUseChartOriginEvenAfterCaching()
    {
        using var profile = new TestProfile();
        profile.CreateSong();
        var settings = new Settings { Port = 0, Preview = false };
        settings.Repositories.Connect("kara.moe");
        var source = Assert.Single(settings.Repositories.Sources);
        using var client = new HttpClient(new MugenServer([]));
        var token = TestContext.Current.CancellationToken;
        await new RepositoryStore(settings.Repositories, client).UpdateAsync(source, token);

        using var host = DesktopHost.Create(settings);
        var catalog = host.Services.GetRequiredService<Catalog>();
        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        var local = Assert.Single(catalog.Songs, song => !song.IsRemote);
        var remote = Assert.Single(catalog.Songs, song => song.IsRemote);
        var browser = host.Services.GetRequiredService<BrowserViewModel>();
        var picker = browser.Picker;
        await picker.RefreshAsync();
        Assert.Equal(catalog.Songs, picker.Visible);
        const string help = "<type in to search>   ↔ songs    ↕ options";
        Assert.Equal(help, picker.Caption(local, 0));
        for (int i = 0; i < 3; i++)
            browser.HandleKey(Key.Up, false, false);
        Assert.Equal(SongBrowser.Row.Source, picker.Focus);
        Assert.Equal("↔ source:  All", picker.Caption(picker.Selected, 0));

        async Task ChangeSource(Key key)
        {
            var applied = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Changed() => applied.TrySetResult();
            browser.SongsChanged += Changed;
            browser.HandleKey(key, false, false);
            await applied.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            browser.SongsChanged -= Changed;
        }

        await ChangeSource(Key.Right);
        Assert.Equal(local, Assert.Single(picker.Visible));
        Assert.Equal(SongSource.Local, Settings.Load().BrowserSource);
        await ChangeSource(Key.Right);
        Assert.Equal(local, Assert.Single(picker.Visible));
        Assert.Contains("Local + cached", picker.Caption(local, 0));
        Assert.Equal(SongSource.LocalCached, Settings.Load().BrowserSource);
        await ChangeSource(Key.Right);
        Assert.Equal(remote, Assert.Single(picker.Visible));
        Assert.Contains("Remote", picker.Caption(remote, 0));
        var reopened = new SongBrowser(catalog, Settings.Load());
        await reopened.RefreshAsync();
        Assert.Equal(remote, Assert.Single(reopened.Visible));
        Assert.Equal(help, reopened.Caption(remote, 0));
        Assert.Null(reopened.PickForAutoplay());
        reopened.Type("Ess");
        Assert.Equal("Ess", reopened.Caption(remote, 0));
        Directory.CreateDirectory(source.MediaFolder);
        File.Copy(profile.Audio, remote.Audio);
        Assert.Contains("[Remote, cached]", picker.Title(remote));
        await ChangeSource(Key.Left);
        Assert.Equal(catalog.Songs, picker.Visible);
        await ChangeSource(Key.Right);
        await ChangeSource(Key.Right);
        Assert.Equal(2, picker.Count);
        Assert.Equal("↔ source:  All", picker.Caption(remote, 0));
        Assert.Equal(SongSource.Both, Settings.Load().BrowserSource);
        Assert.Equal(remote, picker.Selected);
        await ChangeSource(Key.Left);
        picker.ChangeSort(1);
        picker.ChangeFilter(1);
        picker.Type(local.Title);
        await picker.RefreshAsync();
        Assert.Empty(picker.Visible);
        Assert.True(picker.ClearSearchOrFilter());
        await picker.RefreshAsync();
        Assert.Equal(remote, Assert.Single(picker.Visible));
        Assert.Equal(remote, picker.PickForAutoplay());

        await using var app = Remote.Start(settings, catalog, new Playlist(settings));
        using var phone = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        async Task<JsonElement[]> List(string filter) =>
            (await phone.GetFromJsonAsync<JsonElement[]>("/api/getDataBase.json?sort=title&order=descending" + filter, token))!;

        Assert.Equal(2, (await List("")).Length);
        Assert.Equal(local.Id, Assert.Single(await List("&source=local")).GetProperty("ChartId").GetInt64());
        var item = Assert.Single(await List("&source=remote"));
        Assert.Equal(remote.Id, item.GetProperty("ChartId").GetInt64());
        Assert.True(item.GetProperty("IsRemote").GetBoolean());
        Assert.True(item.GetProperty("Available").GetBoolean());
        Assert.DoesNotContain(profile.Temp.FullName, item.GetRawText());
        using var search = await phone.PostAsJsonAsync("/api/search", new { query = remote.Title, source = "local" }, token);
        Assert.Empty((await search.Content.ReadFromJsonAsync<JsonElement[]>(token))!);

        async Task<JsonElement> Page(string view) =>
            await phone.GetFromJsonAsync<JsonElement>("/api/getDataBase.json?page=1&source=" + view, token);

        var cached = await Page("localcached");
        Assert.True(cached.GetProperty("hasRemote").GetBoolean());
        Assert.Equal(2, cached.GetProperty("total").GetInt32());
        using var hits = await phone.PostAsJsonAsync("/api/search", new { query = remote.Title, source = "localcached", page = 1 }, token);
        var first = await hits.Content.ReadFromJsonAsync<JsonElement>(token);
        Assert.Equal(remote.Id, first.GetProperty("songs")[0].GetProperty("ChartId").GetInt64());

        File.Delete(remote.Audio);
        Assert.Null(picker.PickForAutoplay());
        Assert.Equal(1, (await Page("localcached")).GetProperty("total").GetInt32());
        using var suggestions = await phone.PostAsJsonAsync("/api/suggest", new { query = remote.Title, source = "localcached" }, token);
        Assert.Empty((await suggestions.Content.ReadFromJsonAsync<JsonElement[]>(token))!);
        Assert.Equal(1, (await Page("remote")).GetProperty("total").GetInt32());

        source.Enabled = false;
        catalog.Scan([profile.Songs], token: token);
        await picker.RefreshAsync();
        Assert.Equal(local, Assert.Single(picker.Visible));
        Assert.Equal(SongSource.Remote, settings.BrowserSource);
        var fallback = await Page("remote");
        Assert.False(fallback.GetProperty("hasRemote").GetBoolean());
        Assert.Equal(local.Id, fallback.GetProperty("songs")[0].GetProperty("ChartId").GetInt64());
        source.Enabled = true;
        catalog.Scan([profile.Songs], token: token);
        await picker.RefreshAsync();
        Assert.Equal(remote, Assert.Single(picker.Visible));
    }

    [Fact]
    public async Task LocalSongsAndSavedRequestsArePublishedBeforeTheRemainingRepository()
    {
        using var profile = new TestProfile();
        var local = profile.CreateSong(withAudio: true).Song;
        var settings = new Settings();
        settings.Repositories.Connect("kara.moe");
        var source = Assert.Single(settings.Repositories.Sources);
        var fixture = new MugenServer([]);
        using var client = new HttpClient(fixture);
        var token = TestContext.Current.CancellationToken;
        await new RepositoryStore(settings.Repositories, client).UpdateAsync(source, token);
        var original = new Catalog(settings);
        original.Scan([profile.Songs], token: token);
        var remote = Assert.Single(original.ForSource(SongSource.Remote));
        new Playlist(settings).Add(remote, "Guest");
        File.Copy(remote.File, Path.Combine(source.Root, "karaokes", "new.kara.json"));

        var catalog = new Catalog(settings);
        var queue = new Playlist(settings);
        bool published = false;
        await catalog.LoadAsync([profile.Songs], queue, token, () =>
        {
            published = true;
            Assert.True(catalog.ReadyFor(SongSource.Local).IsCompletedSuccessfully);
            Assert.False(catalog.ReadyFor(SongSource.Remote).IsCompleted);
            Assert.Equal(local, Assert.Single(catalog.ForSource(SongSource.Local)));
            Assert.Equal(remote, Assert.Single(catalog.ForSource(SongSource.Remote)));
            Assert.Equal("Guest", Assert.Single(queue.Snapshot()).Entry.Name);
            queue.Add(local, "Next guest");
            settings.Repositories.Offline = true;
        });
        Assert.True(published);
        Assert.True(catalog.ReadyFor(SongSource.Remote).IsCompletedSuccessfully);
        Assert.Equal(3, catalog.Songs.Length);
        Assert.Equal(2, queue.Count);

        // Settings changed during startup apply on the next scan. Neither
        // publication should overwrite requests made after the first one.
        catalog.Scan([profile.Songs], token: token);
        Assert.Equal(local, Assert.Single(catalog.Songs));
        Assert.Equal(["Guest", "Next guest"], queue.Snapshot().Select(r => r.Entry.Name));
        Assert.Equal([source.Catalog], fixture.Requests);
    }

    [Fact]
    public async Task LocalOnlyStartupRestoresRequestsWithoutAnIntermediatePublication()
    {
        using var profile = new TestProfile();
        var local = profile.CreateSong(withAudio: true).Song;
        var settings = new Settings();
        new Playlist(settings).Add(local, "Guest");
        var catalog = new Catalog(settings);
        var queue = new Playlist(settings);
        await catalog.LoadAsync([profile.Songs], queue, TestContext.Current.CancellationToken,
            () => Assert.Fail("All charts were already loaded"));

        Assert.Equal(local, Assert.Single(catalog.Songs));
        Assert.Equal(local, Assert.Single(queue.Snapshot()).Entry.Song);
        Assert.True(catalog.ReadyFor(SongSource.Local).IsCompletedSuccessfully);
        Assert.True(catalog.ReadyFor(SongSource.Remote).IsCompletedSuccessfully);
    }

    [Fact]
    public async Task CancelledStartupReleasesGuestsWaitingForEitherSource()
    {
        var settings = new Settings();
        var catalog = new Catalog(settings);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            catalog.LoadAsync([], new Playlist(settings), new CancellationToken(canceled: true)));
        Assert.True(catalog.ReadyFor(SongSource.Local).IsCompletedSuccessfully);
        Assert.True(catalog.ReadyFor(SongSource.Remote).IsCompletedSuccessfully);
    }

    [AvaloniaFact]
    public async Task RemotePerformanceWaitsForMeasuredGainOnFirstDownloadAndCacheMiss()
    {
        using var profile = new TestProfile();
        using var audio = new DummyAudio();
        var token = TestContext.Current.CancellationToken;
        string path = Path.Combine(profile.Songs, "loud.mp4");
        using var encoder = MediaTools.Ffmpeg("-f", "lavfi", "-i", "anoisesrc=d=3:c=white:a=0.8",
            "-c:a", "aac", path);
        await encoder.WaitForExitAsync(token);
        Assert.Equal(0, encoder.ExitCode);

        var settings = new Settings
        {
            Folders = [],
            Port = 0,
            Preview = false,
            Video = false,
            BrowserSource = SongSource.Remote
        };
        settings.Repositories.Connect("kara.moe");
        var service = new MugenServer(File.ReadAllBytes(path));
        using var client = new HttpClient(service);
        using var host = DesktopHost.Create(settings, client);
        var source = Assert.Single(settings.Repositories.Sources);
        await host.Services.GetRequiredService<RepositoryStore>().UpdateAsync(source, token);
        var catalog = host.Services.GetRequiredService<Catalog>();
        catalog.Scan([], token: token);
        var song = Assert.Single(catalog.Songs);
        await host.Services.GetRequiredService<SongBrowser>().RefreshAsync();
        var screens = host.Services.GetRequiredService<Navigation>();
        var jobs = host.Services.GetRequiredService<BackgroundJobs>();
        screens.Browse();
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnStart() => started.TrySetResult();
                screens.ScreenChanged += OnStart;
                Assert.False(jobs.IsReady(song));
                screens.ChooseSong();
                Assert.True(screens.Current is BrowserViewModel);
                if (attempt == 0)
                {
                    await service.DownloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
                    service.AllowDownload.SetResult();
                }
                await started.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
                screens.ScreenChanged -= OnStart;
                Assert.True(screens.Current is SingingViewModel);
                Assert.True(jobs.IsReady(song));
                Assert.InRange(Loudness.Gain(song.Audio), 0.001, 0.9);
                Assert.Equal(Loudness.Gain(song.Audio), new LoudnessCache().Get(song.Audio)!.Factor);
                screens.Browse();
                File.SetLastWriteTimeUtc(song.Audio, DateTime.UtcNow.AddDays(-1));
            }
            settings.Normalize = false;
            Assert.True(jobs.IsReady(song));
            Assert.Equal([source.Catalog, MugenServer.MediaUrl], service.Requests);
        }
        finally
        {
            await jobs.StopAsync(token);
        }
    }

    [Fact]
    public async Task CatalogRefreshIsIndependentOfMediaAndSurvivesInvalidUpdates()
    {
        using var profile = new TestProfile();
        profile.CreateSong(withAudio: true);
        var source = new Repository
        {
            Catalog = Path.Combine(profile.Temp.FullName, "catalog.zip"),
            Library = profile.Songs
        };
        var settings = new Settings();
        var config = settings.Repositories;
        config.Sources = [source];
        var store = new RepositoryStore(config);
        var catalog = new Catalog(settings);

        using (var zip = ZipFile.Open(source.Catalog, ZipArchiveMode.Create))
        {
            void Write(string path, string value)
            {
                using var writer = new StreamWriter(zip.CreateEntry("repo/json/" + path).Open());
                writer.Write(value);
            }

            Write("karaokes/sample.kara.json", Manifest);
            Write("lyrics/sample.ass", Subtitle);
            Write("tags/artist.tag.json", """{"tag":{"name":"Studio"}}""");
            Write("tags/theme.tag.json", """{"tag":{"i18n":{"eng":"Tests"}}}""");
            Write("../fonts/random.exe", "ignore");
        }

        var token = TestContext.Current.CancellationToken;
        await store.UpdateAsync(source, token);
        config.Sources = [new Repository { Catalog = source.Catalog }];
        catalog.Scan([], token: TestContext.Current.CancellationToken);
        Assert.Empty(catalog.Songs);

        config.Sources = [source];
        catalog.Scan([], token: TestContext.Current.CancellationToken);
        var song = Assert.Single(catalog.Songs);
        Assert.False(song.Available);
        Assert.Equal("Studio", song.Artist);
        Assert.Equal("Tests", song.Collection);
        Assert.Equal(3, song.Duration);
        Assert.Equal(0, store.UsedBytes());
        Assert.False(Directory.Exists(Path.Combine(source.Folder, "fonts")));

        config.Offline = true;
        catalog.Scan([], token: TestContext.Current.CancellationToken);
        Assert.Empty(catalog.Songs);
        await Assert.ThrowsAsync<IOException>(() => store.PrepareAsync(song, token));

        config.Offline = false;
        await Task.WhenAll(store.PrepareAsync(song, token), store.PrepareAsync(song, token));
        Assert.True(song.Available);
        Assert.Equal(new FileInfo(profile.Audio).Length, store.UsedBytes());
        File.WriteAllText(source.Catalog, "invalid");
        await Assert.ThrowsAsync<InvalidDataException>(() => store.UpdateAsync(source, token));
        config.Offline = true;
        catalog.Scan([], token: TestContext.Current.CancellationToken);
        Assert.Equal(song, Assert.Single(catalog.Songs));
        Assert.Equal(song.Audio, Charts.Read(song.File).Song.Audio);

        config.Collection = "Other";
        catalog.Scan([], token: TestContext.Current.CancellationToken);
        Assert.Empty(catalog.Songs);
        Assert.Equal(["Tests"], catalog.Collections);
    }

    [Fact]
    public void ServerNamesReuseExistingCatalogsAndNeedNoSeparateMediaLocation()
    {
        var config = new RepositorySettings();
        Assert.Equal(0, config.Connect(" kara.moe "));
        var source = Assert.Single(config.Sources);
        Assert.Equal("kara.moe", source.Name);
        Assert.Equal("https://kara.moe/downloads/master.zip", source.Catalog);
        Assert.Equal("https://kara.moe/downloads/medias/", source.MediaSource);
        source.Enabled = false;
        Assert.Equal(0, config.Connect("https://KARA.MOE/"));
        Assert.Equal(0, config.Connect(source.Catalog));
        Assert.Same(source, Assert.Single(config.Sources));
        Assert.True(source.Enabled);
        Assert.Equal(1, config.Connect("https://music.example:8443"));
        Assert.Equal("https://music.example:8443/downloads/medias/", config.Sources[1].MediaSource);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://kara.moe")]
    [InlineData("https://example.test/other.zip")]
    [InlineData("/tmp/charts.zip")]
    [InlineData("host.test?secret=123")]
    [InlineData("https://person@example.test")]
    [InlineData("file:///C:/downloads/master.zip")]
    public void RejectsInvalidRepositoryAddresses(string address)
    {
        var config = new RepositorySettings();
        Assert.Throws<ArgumentException>(() => config.Connect(address));
        Assert.Empty(config.Sources);
    }

    [Fact]
    public void RecordingsWithoutChartsAreNeverListed()
    {
        using var profile = new TestProfile();
        profile.CreateSong();
        File.Copy(profile.Audio, Path.Combine(profile.Songs, "unpaired.ogg"));
        File.WriteAllBytes(Path.Combine(profile.Songs, "movie.mp4"), []);
        var catalog = new Catalog(new Settings());
        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        Assert.Equal(profile.Main, Assert.Single(catalog.Songs).File);
        File.Delete(profile.Main);
        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        Assert.Empty(catalog.Songs);
    }

    [AvaloniaFact]
    public async Task AddingTheDefaultRepositoryDownloadsOnlyChartsUntilAGuestQueuesASong()
    {
        using var profile = new TestProfile();
        var token = TestContext.Current.CancellationToken;
        string movie = Path.Combine(profile.Songs, "test.mp4");
        using var encoder = MediaTools.Ffmpeg("-f", "lavfi", "-i", "color=red:s=64x36:r=30:d=2",
            "-f", "lavfi", "-i", "anullsrc=d=2", "-c:v", "mpeg4", "-c:a", "aac", movie);
        await encoder.WaitForExitAsync(token);
        Assert.Equal(0, encoder.ExitCode);

        var settings = new Settings { Folders = [], Normalize = false, Preview = false, Port = 0, Lan = false };
        var fixture = new MugenServer(File.ReadAllBytes(movie));
        using var client = new HttpClient(fixture);
        using var host = DesktopHost.Create(settings, client);
        var jobs = host.Services.GetRequiredService<BackgroundJobs>();
        var queue = host.Services.GetRequiredService<Playlist>();
        var catalog = host.Services.GetRequiredService<Catalog>();
        var menu = host.Services.GetRequiredService<SettingsViewModel>();
        var browser = host.Services.GetRequiredService<BrowserViewModel>();
        await jobs.StartAsync(token);
        try
        {
            await host.Services.GetRequiredService<Desktop>().OpenAsync(openBrowser: true, play: null);
            Assert.Empty(browser.Picker.Visible);
            var refreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            browser.SongsChanged += () => refreshed.TrySetResult();
            menu.Open();
            for (int i = 0; i < 6; i++)
                menu.HandleKey(Key.Down, false);
            menu.HandleKey(Key.Enter, false);
            menu.HandleKey(Key.Enter, false);
            Assert.True(menu.EditingField);
            Assert.Equal("kara.moe", menu.FieldText);
            menu.HandleKey(Key.Enter, false);
            Assert.False(menu.EditingField);
            await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            var source = Assert.Single(Settings.Load().Repositories.Sources);
            var song = Assert.Single(catalog.Songs);
            Assert.Equal(song, Assert.Single(browser.Picker.Visible));
            Assert.Equal(source.Id, song.Repository);
            Assert.False(song.Available);
            Assert.Equal(song.Audio, song.Video);
            using var pictures = new SongPictures("default");
            pictures.BeginFrame(Canvas.Width);
            Assert.Null(pictures.GetCover(song));
            Assert.Null(pictures.LoadVisibleAsync());

            await using var app = Remote.Start(settings, catalog, queue);
            using var phone = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            Assert.Contains("Essai", await phone.GetStringAsync("/api/getDataBase.json", token));
            Assert.Equal([source.Catalog], fixture.Requests);

            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            jobs.LibraryChanged += () => ready.TrySetResult();
            using var response = await phone.PostAsJsonAsync("/api/add",
                new { ChartId = song.Id, RequestedBy = "Guest" }, JsonSerializerOptions.Default, token);
            response.EnsureSuccessStatusCode();
            await fixture.DownloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            Assert.Equal("Guest", Assert.Single(queue.Snapshot()).Entry.Name);
            queue.Add(song);
            Assert.False(song.Available);
            fixture.AllowDownload.SetResult();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), token);

            Assert.True(song.Available);
            Assert.Null(pictures.GetCover(song));
            await pictures.LoadVisibleAsync()!;
            var cover = Assert.IsType<SongPictures.Picture>(pictures.GetCover(song));
            Assert.Equal(16d / 9, cover.Aspect, 2);
            Assert.Null(pictures.LoadVisibleAsync());
            Assert.Equal(song.Audio, Charts.Read(song.File).Song.Audio);
            Assert.True(MediaInfo.Probe(song.Audio).HasAudio);
            settings.Repositories.Offline = true;
            catalog.Scan([], token: TestContext.Current.CancellationToken);
            Assert.Equal(song, Assert.Single(catalog.Songs));
            Assert.Equal(2, queue.Count);
            Assert.Equal([source.Catalog, MugenServer.MediaUrl], fixture.Requests);
        }
        finally
        {
            await jobs.StopAsync(token);
        }
    }

    [AvaloniaFact]
    public async Task CachedOffVocalIsASeparateRepositoryChoiceForDesktopAndGuests()
    {
        using var profile = new TestProfile();
        profile.CreateSong(withAudio: true);
        var token = TestContext.Current.CancellationToken;
        var settings = new Settings
        {
            Folders = [],
            Port = 0,
            Normalize = false,
            Preview = false,
            BrowserSource = SongSource.Remote
        };
        settings.Repositories.Connect("kara.moe");
        var source = Assert.Single(settings.Repositories.Sources);
        var fixture = new MugenServer([]);
        using var client = new HttpClient(fixture);
        var store = new RepositoryStore(settings.Repositories, client);
        await store.UpdateAsync(source, token);
        using var host = DesktopHost.Create(settings, client);
        var jobs = host.Services.GetRequiredService<BackgroundJobs>();
        var catalog = host.Services.GetRequiredService<Catalog>();
        var browser = host.Services.GetRequiredService<BrowserViewModel>();
        var queue = host.Services.GetRequiredService<Playlist>();
        await jobs.StartAsync(token);
        try
        {
            await jobs.InitialLoad;
            await browser.Picker.RefreshAsync();
            var original = Assert.Single(browser.Picker.Visible);
            Directory.CreateDirectory(source.MediaFolder);
            using var encoder = MediaTools.Ffmpeg("-f", "lavfi", "-i", "color=red:s=64x36:r=30:d=3",
                "-i", profile.Audio, "-c:v", "mpeg4", "-c:a", "aac", original.Audio);
            await encoder.WaitForExitAsync(token);
            Assert.Equal(0, encoder.ExitCode);

            // Reuse a matching mix so the shortcut takes the normal completion
            // path without downloading a separation model.
            string audio = Path.ChangeExtension(original.Audio, "off-vocal.ogg");
            File.Copy(profile.Audio, audio);
            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            jobs.LibraryChanged += () => changed.TrySetResult();
            browser.HandleKey(Key.B, ctrl: true, shift: true);
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            await browser.Picker.RefreshAsync();
            var mix = Assert.Single(browser.Picker.Visible, song => song.Audio == audio);
            Assert.Equal([original, mix], browser.Picker.Visible);
            Assert.Equal("Essai (Off-vocal)", mix.Title);
            Assert.Equal(source.Id, mix.Repository);
            Assert.True(mix.Available);
            Assert.NotEqual(original.Id, mix.Id);
            Assert.NotEqual(original.File, mix.File);
            Assert.Empty(catalog.ForSource(SongSource.Local));
            Assert.Equal([original, mix], catalog.ForSource(SongSource.LocalCached));

            await using var app = Remote.Start(settings, catalog, queue);
            using var phone = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            var listing = await phone.GetFromJsonAsync<JsonElement[]>("/api/getDataBase.json?source=remote", token);
            Assert.Equal([original.Id, mix.Id], listing!.Select(row => row.GetProperty("ChartId").GetInt64()));
            using var response = await phone.PostAsJsonAsync("/api/add",
                new { ChartId = mix.Id, RequestedBy = "Guest" }, JsonSerializerOptions.Default, token);
            response.EnsureSuccessStatusCode();
            var request = Assert.Single(queue.Snapshot()).Entry;
            Assert.Equal(mix, request.Song);
            var choice = new SongSelection(mix.File, request);
            Assert.Equal(mix, choice.Song);
            Assert.Equal("Cue", choice.Chart.Parts[0].Lines[0].Notes[0].Text);
            Assert.Equal(original.Video, choice.Song.Video);
            Assert.Equal(original.Audio, choice.Song.SourceMedia);
            var tracks = new AudioTracks(choice.Song, AudioMode.Performance);
            Assert.Equal(audio, tracks.Selected);
            tracks.Cycle();
            Assert.Equal(original.Audio, tracks.Selected);
            choice.Reload();
            Assert.Equal(mix, choice.Song);

            await store.UpdateAsync(source, token);
            settings.Repositories.Offline = true;
            var restored = new Playlist(settings);
            var refreshed = new Catalog(settings);
            await refreshed.LoadAsync([], restored, token);
            Assert.Equal([original, mix], refreshed.Songs);
            Assert.Equal(mix, Assert.Single(restored.Snapshot()).Entry.Song);
            Assert.Equal([source.Catalog, source.Catalog], fixture.Requests);

            changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            jobs.ClearRecordings(source);
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            Assert.True(mix.Available);
            Assert.Equal([original, mix], catalog.Songs);
            queue.Clear();
            changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            jobs.ClearRecordings(source);
            await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            Assert.Empty(catalog.Songs);
            Assert.Empty(Directory.GetFiles(source.MediaFolder));
        }
        finally
        {
            await jobs.StopAsync(token);
        }
    }

    [Fact]
    public async Task CachedMixRequiresBothFilesAndIsNeverFetchedFromTheServer()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        settings.Repositories.Connect("kara.moe");
        var source = Assert.Single(settings.Repositories.Sources);
        var fixture = new MugenServer([]);
        using var client = new HttpClient(fixture);
        var store = new RepositoryStore(settings.Repositories, client);
        var token = TestContext.Current.CancellationToken;
        await store.UpdateAsync(source, token);
        var catalog = new Catalog(settings);
        catalog.Scan([], token: token);
        var song = Assert.Single(catalog.Songs);
        Directory.CreateDirectory(source.MediaFolder);
        string audio = Path.ChangeExtension(song.Audio, "off-vocal.ogg");
        File.WriteAllBytes(audio, []);
        catalog.Scan([], token: token);
        Assert.Equal(song, Assert.Single(catalog.Songs));

        File.WriteAllBytes(song.Audio, []);
        catalog.Scan([], token: token);
        var mix = Assert.Single(catalog.Songs, s => s.Audio == audio);
        File.Delete(audio);
        Assert.False(mix.Available);
        Assert.Equal(song, Assert.Single(catalog.ForSource(SongSource.LocalCached)));
        await Assert.ThrowsAsync<IOException>(() => store.PrepareAsync(mix, token));
        Assert.Throws<InvalidDataException>(() => Charts.Read(mix.File));
        Assert.Equal([source.Catalog], fixture.Requests);
        catalog.Scan([], token: token);
        Assert.Equal(song, Assert.Single(catalog.Songs));
    }

    [Fact]
    public async Task RestoredQueueDoesNotCacheAnInvalidResponse()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var config = settings.Repositories;
        config.Connect("kara.moe");
        var fixture = new MugenServer([0, 1, 2]);
        using var client = new HttpClient(fixture);
        var store = new RepositoryStore(config, client);
        var token = TestContext.Current.CancellationToken;
        var source = Assert.Single(config.Sources);
        await store.UpdateAsync(source, token);
        var catalog = new Catalog(settings);
        catalog.Scan([], token: TestContext.Current.CancellationToken);
        var song = Assert.Single(catalog.Songs);
        new Playlist(settings).Add(song);

        var queue = new Playlist(settings);
        await using var downloads = new MediaDownloads(store, queue, settings);
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        downloads.Failed += error => failed.TrySetResult(error);
        downloads.Start();
        fixture.AllowDownload.SetResult();
        queue.Restore(catalog.Songs);
        Assert.IsType<InvalidDataException>(await failed.Task.WaitAsync(TimeSpan.FromSeconds(10), token));
        Assert.Empty(Directory.GetFiles(source.MediaFolder));
        Assert.False(song.Available);
        Assert.Single(queue.Snapshot());
    }

    sealed class MugenServer(byte[] movie, string manifest = Manifest) : HttpMessageHandler
    {
        public const string MediaUrl = "https://kara.moe/downloads/medias/Demo%20%231%20%2B%20100%25.mp4";
        public List<string> Requests { get; } = [];
        public TaskCompletionSource DownloadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllowDownload { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            string url = request.RequestUri!.AbsoluteUri;
            Requests.Add(url);
            if (url == MediaUrl)
            {
                DownloadStarted.TrySetResult();
                await AllowDownload.Task.WaitAsync(token);
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(movie) };
            }

            Assert.Equal("https://kara.moe/downloads/master.zip", url);
            using var archive = new MemoryStream();
            using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
            {
                void Write(string path, string value)
                {
                    using var writer = new StreamWriter(zip.CreateEntry("repo/" + path).Open());
                    writer.Write(value);
                }

                Write("karaokes/sample.kara.json", manifest.Replace("back.ogg", "Demo #1 + 100%.mp4"));
                Write("lyrics/sample.ass", Subtitle);
                Write("karaokes/missing.kara.json", Manifest.Replace("sample.ass", "missing.ass"));
                Write("karaokes/empty.kara.json", Manifest.Replace("sample.ass", "empty.ass"));
                Write("lyrics/empty.ass", "[Events]");
            }
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(archive.ToArray()) };
        }
    }
}
