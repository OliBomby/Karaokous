using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karaokous.Tests;

/// <summary>Exercises saved profiles and cache recovery across application launches.</summary>
public sealed class ProfileTests
{
    static string ProfileFile(string name) => Path.Combine(Storage.Home, name);

    // Replacing a file should be detectable even on file systems with coarse timestamps.
    static DateTime Backdate(string path)
    {
        File.SetLastWriteTimeUtc(path, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        return File.GetLastWriteTimeUtc(path);
    }

    [Fact]
    public void SeparatesLegacySongDataAndSavesPreferencesIndependently()
    {
        using var profile = new TestProfile();
        var song = profile.CreateSong().Song;
        var path = ProfileFile("settings.json");
        var data = ProfileFile("songs.json");
        Storage.Save("settings.json", new
        {
            Volume = 60,
            Gaps = new Dictionary<string, int> { [song.File] = -150 },
            Plays = new Dictionary<string, int> { [song.File] = 7 },
            Broken = new[] { song.File },
            Favorites = new[] { song.File }
        });

        var settings = Settings.Load();
        Assert.Equal(24, settings.MenuVolume);
        settings.Save();
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var name in new[] { "Gaps", "Plays", "Broken", "Favorites" })
            Assert.False(json.RootElement.TryGetProperty(name, out _));

        var stamp = Backdate(data);
        settings = Settings.Load();
        settings.Volume = 90;
        settings.Save();
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(data));
        Assert.Equal(-150, settings.Gaps[song.File]);
        Assert.Contains(song.File, settings.Favorites);
        Assert.Contains(song.File, settings.Broken);

        stamp = Backdate(path);
        settings.MarkBroken(song, false);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        settings.RecordPlay(song);
        settings.Save();
        var restored = Settings.Load();
        Assert.Equal(90, restored.Volume);
        Assert.Equal(8, restored.Plays[song.File]);
        Assert.Empty(restored.Broken);
    }

    [Fact]
    public void FailedMigrationKeepsTheOriginalAndAnInterruptedMigrationPrefersTheNewData()
    {
        using var profile = new TestProfile();
        const string legacy = """{"Favorites":["a"],"Plays":{"a":1}}""";
        File.WriteAllText(ProfileFile("settings.json"), legacy);
        var settings = Settings.Load();
        var blocker = Directory.CreateDirectory(ProfileFile("songs.json.tmp"));
        Assert.ThrowsAny<UnauthorizedAccessException>(settings.Save);
        Assert.Equal(legacy, File.ReadAllText(ProfileFile("settings.json")));
        blocker.Delete();

        settings.Favorites.Clear();
        settings.SaveSongs();
        var restored = Settings.Load();
        Assert.Empty(restored.Favorites);
        Assert.Equal(1, restored.Plays["a"]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(11)]
    public void CatalogRebuildsOldMetadataAndReusesCurrentEntries(int version)
    {
        using var profile = new TestProfile();
        File.WriteAllBytes(profile.Audio, []);
        var multi = Path.Combine(profile.Songs, "multi.ass");
        var single = Path.Combine(profile.Songs, "single.ass");
        File.WriteAllText(multi, """
            [Events]
            Dialogue: 0,0:00:01.00,0:00:03.00,Default,,0,0,0,,One
            Dialogue: 0,0:00:02.56,0:00:05.00,Default,,0,0,0,,Two
            """);
        File.Copy(multi, single);
        var catalog = new Catalog();
        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);

        var cache = Storage.Load<Dictionary<string, JsonNode>>("catalog.json");
        cache[multi]["Version"] = version;
        cache[multi]["Song"]!["Voices"] = 2;
        // Leave the second entry on the current version to verify cache reuse.
        cache[single]["Song"]!["Title"] = "Already cached";
        Storage.Save("catalog.json", cache);

        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        Assert.Equal(1, Assert.Single(catalog.Songs, s => s.File == multi).Voices);
        Assert.Equal("Already cached", Assert.Single(catalog.Songs, s => s.File == single).Title);
    }

    [Fact]
    public void CatalogSkipsUnchangedWritesAndDetectsReplacementsAndDeletions()
    {
        using var profile = new TestProfile();
        profile.CreateSong();
        var catalog = new Catalog();
        var path = ProfileFile("catalog.json");
        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        var stamp = Backdate(path);
        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        catalog.Scan([profile.Songs], force: true, token: TestContext.Current.CancellationToken);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));

        // A forced scan must notice changed metadata even with the original timestamps.
        var modified = File.GetLastWriteTimeUtc(profile.Main);
        var directoryStamp = Directory.GetLastWriteTimeUtc(profile.Songs);
        File.WriteAllText(profile.Main, File.ReadAllText(profile.Main).Replace("Été", "Summer"));
        File.SetLastWriteTimeUtc(profile.Main, modified);
        Directory.SetLastWriteTimeUtc(profile.Songs, directoryStamp);
        catalog.Scan([profile.Songs], force: true, token: TestContext.Current.CancellationToken);
        Assert.Equal("Summer", Assert.Single(catalog.Songs).Title);
        Assert.NotEqual(stamp, File.GetLastWriteTimeUtc(path));
        stamp = Backdate(path);

        string moved = Path.Combine(profile.Songs, "new.txt");
        File.Move(profile.Main, moved);
        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        Assert.Equal(moved, Assert.Single(catalog.Songs).File);
        Assert.NotEqual(stamp, File.GetLastWriteTimeUtc(path));
        File.Delete(moved);
        catalog.Scan([profile.Songs], token: TestContext.Current.CancellationToken);
        Assert.Equal("{}", File.ReadAllText(path));
    }

    [Fact]
    public void LoudnessRecoversCompletedBatchesAndRetiresOnlyMissingRecordings()
    {
        using var profile = new TestProfile();
        var level = new Loudness.Level(1234, -2, .8, true);
        var snapshot = ProfileFile("loudness.json");
        var journal = ProfileFile("loudness.jsonl");
        Storage.Save("loudness.json", new Dictionary<string, Loudness.Level> { ["gone"] = level });
        var stamp = Backdate(snapshot);
        var cache = new LoudnessCache();

        for (int i = 0; i < 100; i++)
            cache.Update($"audio-{i}", level);

        Assert.Equal(stamp, File.GetLastWriteTimeUtc(snapshot));
        Assert.Single(File.ReadLines(journal));
        File.AppendAllText(journal, """{"partial":""");
        cache = new LoudnessCache();
        Assert.Equal(level, cache.Get("audio-99"));
        for (int i = 100; i < 200; i++)
            cache.Update($"audio-{i}", level);

        cache = new LoudnessCache();
        Assert.Equal(level, cache.Get("audio-199"));
        cache.Update("extra", level);
        cache.Finish(null);
        Assert.False(File.Exists(journal));
        cache = new LoudnessCache();
        Assert.Equal(level, cache.Get("gone"));
        Assert.Equal(level, cache.Get("extra"));

        cache.Finish(["extra"]);
        cache = new LoudnessCache();
        Assert.Null(cache.Get("gone"));
        Assert.Equal(level, cache.Get("extra"));
        Assert.DoesNotContain("Factor", File.ReadAllText(snapshot));
        stamp = Backdate(snapshot);
        cache.Update("extra", level);
        cache.Finish(["extra"]);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(snapshot));
    }
}
