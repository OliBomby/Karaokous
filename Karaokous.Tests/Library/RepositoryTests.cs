using System.IO.Compression;
using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Karaokous.Tests;

public sealed class RepositoryTests
{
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

    [Fact]
    public void AdjacentMugenManifestTakesPriorityAndCannotEscapeTheLibrary()
    {
        using var profile = new TestProfile();
        var path = Path.Combine(profile.Songs, "sample.kara.json");
        File.WriteAllText(path, Manifest);
        File.WriteAllText(Path.Combine(profile.Songs, "sample.ass"), Subtitle);
        File.WriteAllBytes(profile.Audio, []);
        var catalog = new Catalog();
        catalog.Scan([profile.Songs]);
        Assert.Equal(path, Assert.Single(catalog.Songs).File);
        var (song, chart) = Charts.Read(path);
        Assert.Equal("Essai", song.Title);
        Assert.Equal(1.5, chart.Parts[0].Lines[0].End);

        File.WriteAllText(path, Manifest.Replace("back.ogg", "../back.ogg"));
        Assert.Throws<InvalidDataException>(() => Charts.Read(path));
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
        source.Library = "";
        catalog.Scan([]);
        Assert.Empty(catalog.Songs);
        Assert.True(Assert.Single(catalog.Browse).NeedsLibrary);

        source.Library = profile.Songs;
        catalog.Scan([]);
        var song = Assert.Single(catalog.Songs);
        Assert.False(song.Available);
        Assert.Equal("Studio", song.Artist);
        Assert.Equal("Tests", song.Collection);
        Assert.Equal(3, song.Duration);
        Assert.Equal(0, store.UsedBytes());
        Assert.False(Directory.Exists(Path.Combine(source.Folder, "fonts")));

        config.Offline = true;
        catalog.Scan([]);
        Assert.Empty(catalog.Songs);
        await Assert.ThrowsAsync<IOException>(() => store.PrepareAsync(song, token));

        config.Offline = false;
        await Task.WhenAll(store.PrepareAsync(song, token), store.PrepareAsync(song, token));
        Assert.True(song.Available);
        Assert.Equal(new FileInfo(profile.Audio).Length, store.UsedBytes());
        File.WriteAllText(source.Catalog, "invalid");
        await Assert.ThrowsAsync<InvalidDataException>(() => store.UpdateAsync(source, token));
        config.Offline = true;
        catalog.Scan([]);
        Assert.Equal(song, Assert.Single(catalog.Songs));
        Assert.Equal(song.Audio, Charts.Read(song.File).Song.Audio);

        config.Collection = "Other";
        catalog.Scan([]);
        Assert.Empty(catalog.Songs);
        Assert.Equal(["Tests"], catalog.Collections);
    }

    [AvaloniaFact]
    public async Task GuestQueuePreparesARecordingFromTheConnectedLibrary()
    {
        using var profile = new TestProfile();
        profile.CreateSong(withAudio: true);
        var source = new Repository { Catalog = "fixture", Library = profile.Songs };
        var settings = new Settings { Folders = [], Normalize = false };
        settings.Repositories.Sources = [source];
        var token = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(Path.Combine(source.Root, "karaokes"));
        Directory.CreateDirectory(Path.Combine(source.Root, "lyrics"));
        File.WriteAllText(Path.Combine(source.Root, "karaokes", "sample.kara.json"), Manifest);
        File.WriteAllText(Path.Combine(source.Root, "lyrics", "sample.ass"), Subtitle);

        using var host = DesktopHost.Create(settings);
        var jobs = host.Services.GetRequiredService<BackgroundJobs>();
        var queue = host.Services.GetRequiredService<Playlist>();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        jobs.LibraryChanged += () => ready.TrySetResult();
        await jobs.StartAsync(token);
        try
        {
            await jobs.InitialLoad;
            var song = Assert.Single(host.Services.GetRequiredService<Catalog>().Songs);
            Assert.False(song.Available);
            await Task.Run(() => queue.Add(song, "Guest"), token);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            Assert.True(song.Available);
            Assert.Equal(song.Audio, Charts.Read(song.File).Song.Audio);
            Assert.Equal("Guest", Assert.Single(queue.Snapshot()).Entry.Name);
        }
        finally
        {
            await jobs.StopAsync(token);
        }
    }

    [Fact]
    public async Task UnisonOnlySendsSearchMetadataAndRequiresAnExplicitSave()
    {
        using var profile = new TestProfile();
        profile.CreateSong(withAudio: true);
        string file = Path.Combine(profile.Songs, "Example - A & B.ogg");
        File.Copy(profile.Audio, file);
        var settings = new Settings();
        settings.Repositories.ShowRecordings = true;
        var catalog = new Catalog(settings);
        catalog.Scan([profile.Songs]);
        Assert.Single(catalog.Songs);
        var uncharted = Assert.Single(catalog.Browse, s => s.NeedsLyrics);

        using var client = new HttpClient(new FakeUnison()) { BaseAddress = new Uri("https://example.test/") };
        var service = new Unison(client);
        var match = Assert.Single(await service.SearchAsync(uncharted, TestContext.Current.CancellationToken));
        var preview = await service.PreviewAsync(match, 3, TestContext.Current.CancellationToken);
        Assert.False(File.Exists(Path.ChangeExtension(file, ".lrc")));
        Assert.Equal("Cue", preview.Chart.Parts[0].Lines[0].Notes[0].Text);
        var path = preview.Save(file);
        Assert.Equal("Editor", UnisonCredit.For(path)?.DisplayName);
        Assert.Equal(file, Charts.Read(path).Song.Audio);
        catalog.Scan([profile.Songs]);
        Assert.Equal(2, catalog.Songs.Length);
        Assert.DoesNotContain(catalog.Browse, s => s.NeedsLyrics);

        File.WriteAllText(path, "personal edit");
        Assert.Throws<IOException>(() => preview.Save(file));
        Assert.Equal("personal edit", File.ReadAllText(path));
    }

    [AvaloniaFact]
    public async Task BrowserShowsLinkedCreditsAndCanCancelWithoutInstalling()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        profile.CreateSong(withAudio: true);
        string file = Path.Combine(profile.Songs, "Example - A & B.ogg");
        File.Copy(profile.Audio, file);
        var settings = new Settings { Preview = false, Normalize = false };
        settings.Repositories.ShowRecordings = true;
        using var client = new HttpClient(new FakeUnison()) { BaseAddress = new Uri("https://example.test/") };
        using var host = DesktopHost.Create(settings, new Unison(client));
        host.Services.GetRequiredService<Catalog>().Scan([profile.Songs]);
        var browser = host.Services.GetRequiredService<BrowserViewModel>();
        await browser.Picker.RefreshAsync();
        Assert.True(browser.Selected!.NeedsLyrics);
        Assert.Equal(BrowserViewModel.Result.Stay, browser.ChooseSong());

        using var theme = new MenuTheme("default");
        var window = host.Services.GetRequiredService<MainWindow>();
        var view = new BrowserView { DataContext = browser };
        ThemeText.SetPalette(view, theme);
        window.Content = view;
        window.Show();
        browser.HandleKey(Key.U, true, false);
        var lookup = Assert.IsType<UnisonLookup>(browser.Lookup);
        Assert.Contains("linesync", lookup.Match);
        browser.HandleKey(Key.Enter, false, false);
        for (int i = 0; i < 100 && lookup.Credit == null; i++)
            await Task.Delay(20, TestContext.Current.CancellationToken);

        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(lookup.Credit);
        var links = view.GetVisualDescendants().OfType<HyperlinkButton>().Where(b => b.IsEffectivelyVisible);
        Assert.Equal([lookup.Credit.SongPage, lookup.Credit.Profile], links.Select(b => b.NavigateUri));
        browser.Back();
        Assert.Null(browser.Lookup);
        Assert.False(File.Exists(Path.ChangeExtension(file, ".lrc")));
        browser.ClosePreview();
        window.Close();
    }

    sealed class FakeUnison : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Content);
            string body = request.RequestUri!.PathAndQuery switch
            {
                "/lyrics/search?q=Example%20A%20%26%20B&limit=20" => """
                    {"success":true,"data":[
                     {"id":1,"artist":"Example","song":"A & B","format":"plain","syncType":"plain"},
                     {"id":2,"artist":"Example","song":"A & B","format":"lrc","syncType":"linesync"}]}
                    """,
                "/lyrics/2" => """
                    {"success":true,"data":{"format":"lrc","videoId":"example","lyrics":"[00:00.50]Cue",
                     "submitter":{"displayName":"Editor","keyId":"user"}}}
                    """,
                _ => throw new InvalidOperationException("Unexpected Unison request")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}
