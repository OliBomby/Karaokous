using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Karaokous.Tests;

/// <summary>Drives home, folder, browser and part-selection controls without a desktop window.</summary>
public sealed class NavigationTests
{
    [AvaloniaFact]
    public async Task DesktopAcceptsInputBeforeTheInitialLibraryIsReady()
    {
        using var profile = new TestProfile();
        using var output = new DummyAudio();
        profile.CreateSong();
        var settings = new Settings { Folders = [profile.Songs], Normalize = false, Preview = false, Port = 0 };
        using var host = DesktopHost.Create(settings);
        var token = TestContext.Current.CancellationToken;
        var desktop = host.Services.GetRequiredService<Desktop>();
        var queue = host.Services.GetRequiredService<Playlist>();
        using var resume = new ManualResetEventSlim();
        var restoring = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void HoldStartup()
        {
            restoring.TrySetResult();
            if (!resume.Wait(TimeSpan.FromSeconds(10), token))
                throw new TimeoutException("Timed out waiting for the menu to respond");
        }

        queue.Changed += HoldStartup;
        await host.StartAsync(token);
        try
        {
            await restoring.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            var opening = desktop.OpenAsync(openBrowser: false, play: null);
            Assert.False(desktop.LibraryLoaded);
            desktop.KeyDown(Key.Down, KeyModifiers.None, 768);
            desktop.KeyDown(Key.Down, KeyModifiers.None, 768);
            desktop.KeyDown(Key.Enter, KeyModifiers.None, 768);
            Assert.True(desktop.Current is SettingsViewModel);
            desktop.Back();
            desktop.KeyDown(Key.Up, KeyModifiers.None, 768);
            desktop.KeyDown(Key.Up, KeyModifiers.None, 768);
            desktop.KeyDown(Key.Enter, KeyModifiers.None, 768);
            Assert.True(desktop.Current is BrowserViewModel);
            desktop.Type("été");
            resume.Set();
            await opening.WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.True(desktop.LibraryLoaded);
            var browser = Assert.IsType<BrowserViewModel>(desktop.Current.Value);
            Assert.Equal(profile.Main, browser.Selected?.File);
            Assert.Equal("été", browser.Picker.Caption(browser.Selected, 0));
        }
        finally
        {
            resume.Set();
            queue.Changed -= HoldStartup;
            await host.StopAsync(token);
        }
    }

    [AvaloniaFact]
    public void LyricPreviewOnlyRefreshesWhenTheSampleChanges()
    {
        using var profile = new TestProfile();
        using var host = DesktopHost.Create(new Settings());
        var menu = host.Services.GetRequiredService<SettingsViewModel>();
        using var theme = new MenuTheme("default");
        var actions = new MenuActions(host.Services.GetRequiredService<Desktop>());
        int updates = 0;
        menu.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(menu.Sample))
                updates++;
        };

        menu.Open();
        menu.Move(1);
        menu.HandleKey(Key.Enter, false); // Lyrics
        menu.HandleKey(Key.Enter, false); // Layout
        menu.RefreshView(theme, actions, 768);
        Assert.Equal(1, updates);
        menu.Move(1);
        menu.RefreshView(theme, actions, 720);
        Assert.Equal(1, updates);
        menu.HandleKey(Key.Right, false);
        menu.RefreshView(theme, actions, 720);
        Assert.Equal(2, updates);
        menu.HandleKey(Key.R, true);
        menu.RefreshView(theme, actions, 720);
        Assert.Equal(3, updates);
        Assert.True(menu.TryGoBack());
        menu.RefreshView(theme, actions, 720);
        Assert.Null(menu.Sample);
        Assert.Equal(4, updates);
    }

    [AvaloniaFact]
    public void LyricMenusSaveAndResetOutlineAndColorChoices()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        using var host = DesktopHost.Create(settings);
        var menu = new SettingsOptions(settings, host.Services.GetRequiredService<Display>(),
            host.Services.GetRequiredService<GuestServer>(), () => { },
            (_, _, _, _) => Assert.Fail("Lyric choices should never open a text editor"),
            host.Services.GetRequiredService<BackgroundJobs>()).CreateMenu(() => { }, () => { });

        int Row(string title) => Enumerable.Range(0, menu.Count).Single(i => menu.Title(i) == title);
        Assert.Equal(["Game", "Lyrics", "Graphic"], Enumerable.Range(0, 3).Select(menu.Title));
        menu.Activate(Row("Lyrics"));
        Assert.False(menu.Editing);
        menu.Activate(Row("Appearance"));
        menu.Select(Row("Outline thickness"));
        Assert.Equal("Thick (outside)", menu.Value);
        for (int i = 0; i < 4; i++)
            menu.Step(-1);
        Assert.Equal("Theme", menu.Value);
        menu.Step(1);
        Assert.Equal("Off", menu.Value);
        menu.Step(1);
        Assert.Equal("Thin (outside)", menu.Value);
        menu.Step(1);
        Assert.Equal("Medium (outside)", menu.Value);
        settings.Save();
        var restored = Settings.Load().Lyrics;
        Assert.Equal(3, restored.Outline);
        Assert.True(restored.OutsideOutline);
        for (int i = 0; i < 4; i++)
            menu.Step(1);
        Assert.Equal("Medium (centered)", menu.Value);
        Assert.False(settings.Lyrics.OutsideOutline);
        menu.HandleKey(Key.R, true);
        Assert.Equal("Thick (outside)", menu.Value);
        Assert.True(menu.Back());

        menu.Activate(Row("Colors"));
        Assert.True(menu.PreviewLyrics);
        Assert.Equal("Theme", menu.Value);
        menu.Activate(Row("Lyrics"));
        Assert.Equal("Red", menu.Value);
        menu.Step(1);
        Assert.Equal("Blue", menu.Value);
        menu.Step(1);
        Assert.Equal("Green", menu.Value);
        var selected = settings.Lyrics.Current;
        Assert.DoesNotContain("Upcoming lyrics", Enumerable.Range(0, menu.Count).Select(menu.Title));
        Assert.DoesNotContain("High contrast", Enumerable.Range(0, menu.Count).Select(menu.Title));
        menu.Select(Row("Singer colors"));
        Assert.Equal("Chart + generated", menu.Value);
        menu.Step(-1);
        Assert.Equal("Chart", menu.Value);
        menu.Step(-1);
        Assert.Equal("Off", menu.Value);
        menu.Select(Row("Singer symbols"));
        Assert.Equal("Chart + generated", menu.Value);
        menu.Step(-1);
        Assert.Equal("Chart", menu.Value);
        menu.Step(-1);
        Assert.Equal("Off", menu.Value);
        settings.Save();
        Assert.Equal(SingerStyleMode.Off, Settings.Load().Lyrics.SingerSymbols);
        menu.HandleKey(Key.R, true);
        Assert.Equal("Chart + generated", menu.Value);
        Assert.Equal(SingerStyleMode.Off, settings.Lyrics.SingerColors);
        menu.Select(Row("Highlight"));
        Assert.Equal("Theme", menu.Value);
        Assert.True(menu.Back());

        Assert.Equal(["Layout", "Appearance", "Colors", "Effects", "Pronunciation"],
            Enumerable.Range(0, menu.Count).Select(menu.Title));
        menu.Activate(Row("Layout"));
        Assert.Equal("Karaokous", menu.Value);
        menu.Select(Row("Line transition"));
        Assert.Equal("Slide", menu.Value);
        int revision = menu.PreviewRevision;
        menu.Step(1);
        Assert.Equal(revision + 1, menu.PreviewRevision);
        Assert.Equal(LineTransition.Fade, settings.Lyrics.Transition);
        menu.Select(Row("Preview time"));
        Assert.Equal("4 s", menu.Value);
        menu.Step(-1);
        Assert.Equal(3.5, settings.Lyrics.PreviewSeconds);
        settings.Save();
        var layout = Settings.Load().Lyrics;
        Assert.Equal(LineTransition.Fade, layout.Transition);
        Assert.Equal(3.5, layout.PreviewSeconds);
        menu.HandleKey(Key.R, true);
        Assert.Equal(4, settings.Lyrics.PreviewSeconds);
        menu.Select(Row("Line transition"));
        menu.HandleKey(Key.R, true);
        Assert.Equal("Slide", menu.Value);
        menu.Select(Row("Lyric position"));
        Assert.Equal("Bottom", menu.Value);
        menu.Step(1);
        Assert.Equal("Center", menu.Value);
        menu.HandleKey(Key.R, true);
        Assert.Equal("Bottom", menu.Value);
        menu.Activate(Row("Rendering mode"));
        Assert.Equal("Subtitles", menu.Value);
        Assert.Contains("F8", menu.Hint);
        menu.Activate(Row("Singer layout"));
        menu.Step(1);
        Assert.Equal(SingerLayout.Combined, settings.Lyrics.Layout);
        Assert.Equal(SingerStyleMode.ChartAndGenerated, settings.Lyrics.SingerColors);
        Assert.True(menu.Back());
        menu.Activate(Row("Effects"));
        Assert.DoesNotContain("Line transition", Enumerable.Range(0, menu.Count).Select(menu.Title));
        Assert.True(menu.Back());
        menu.Activate(Row("Colors"));
        menu.Select(Row("Singer colors"));
        menu.Step(-1);
        Assert.Equal(SingerStyleMode.Chart, settings.Lyrics.SingerColors);
        Assert.Equal(selected, settings.Lyrics.Current);
        settings.Save();
        var saved = Settings.Load().Lyrics;
        Assert.Equal(RenderingMode.Subtitles, saved.Rendering);
        Assert.Equal(SingerLayout.Combined, saved.Layout);
        Assert.Equal(SingerStyleMode.Chart, saved.SingerColors);
        Assert.Equal(SingerStyleMode.ChartAndGenerated, saved.SingerSymbols);
        menu.Step(-1);
        Assert.Equal(SingerStyleMode.Off, settings.Lyrics.SingerColors);
        Assert.Equal(SingerLayout.Separate, settings.Lyrics.Layout);
        menu.HandleKey(Key.R, true);
        Assert.Equal(SingerStyleMode.ChartAndGenerated, settings.Lyrics.SingerColors);
        Assert.True(menu.Back());
        menu.Activate(Row("Pronunciation"));
        Assert.DoesNotContain("Backing vocals", Enumerable.Range(0, menu.Count).Select(menu.Title));
        Assert.True(menu.Back());
        menu.Activate(Row("Colors"));
        Assert.Equal("Green", menu.Value);
        menu.HandleKey(Key.R, true);
        Assert.Equal("Theme", menu.Value);
        Assert.True(menu.Back());
        Assert.DoesNotContain("Singer colors", Enumerable.Range(0, menu.Count).Select(menu.Title));
        Assert.All(LyricColors.Choices, choice =>
            Assert.DoesNotContain("#", LyricColors.Label(choice)));
    }

    [Fact]
    public void RemovedProfileThemeFallsBackButAnExplicitTypoIsReported()
    {
        using var profile = new TestProfile();
        new Settings { Theme = "removed" }.Save();
        var program = new Karaokous.Program([]);
        Assert.True(program.ReadArguments());
        Assert.Equal("default", program.ConfigureLibrary().Theme);

        var explicitTheme = new Karaokous.Program(["--theme", "removed"]);
        Assert.True(explicitTheme.ReadArguments());
        Assert.Throws<ArgumentException>(() => explicitTheme.ConfigureLibrary());
    }

    [Fact]
    public void HomeMenuRespondsToKeys()
    {
        using var profile = new TestProfile();

        string? action = null;
        var home = new HomeViewModel(
            () => action = "perform",
            () => action = "playlist",
            () => action = "configure",
            () => action = "quit");

        foreach (string expected in new[] { "perform", "playlist", "configure", "quit", "perform" })
        {
            home.HandleKey(Key.Enter);
            Assert.True(action == expected, $"home selects {expected}");
            home.HandleKey(Key.Down);
        }

        action = null;
        home.HandleKey(Key.Escape);
        Assert.Null(action);
        home.HandleKey(Key.Up);
        home.HandleKey(Key.Enter);
        Assert.Equal("configure", action);
        home.HandleKey(Key.Escape);
        Assert.Equal("configure", action);
        home.HandleKey(Key.Escape);
        Assert.Equal("quit", action);
    }

    [AvaloniaFact]
    public void HomeEscapeRequiresASeparatePressToQuit()
    {
        using var profile = new TestProfile();
        using var host = DesktopHost.Create(new Settings());
        var window = host.Services.GetRequiredService<MainWindow>();
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        void EscapeDown() => window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });

        window.Show();
        try
        {
            EscapeDown();
            EscapeDown();
            Assert.False(stopping.IsCancellationRequested);
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Escape });
            EscapeDown();
            Assert.True(stopping.IsCancellationRequested);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void HomeHighlightMovesContinuouslyAndReversesMidStep()
    {
        using var profile = new TestProfile();
        using var host = DesktopHost.Create(new Settings());
        using var theme = new MenuTheme("default");
        var actions = new MenuActions(host.Services.GetRequiredService<Desktop>());
        var home = new HomeViewModel(() => { }, () => { }, () => { }, () => { });
        var animation = new ChoiceListAnimation();
        void Refresh() => home.RefreshView(theme, actions, 768, true, null);

        Refresh();
        animation.Start(home);
        double initial = home.SelectionY;
        home.Move(1);
        Refresh();
        Assert.True(home.Rows[1].Selected);
        Assert.True(animation.Tick(home, 0));
        Assert.Equal(initial, home.SelectionY);
        Assert.True(animation.Tick(home, .05));
        Assert.Equal(initial + home.Step / 2, home.SelectionY, 6);
        home.Move(-1);
        Refresh();
        Assert.True(animation.Tick(home, .075));
        Assert.Equal(initial + home.Step / 4, home.SelectionY, 6);
        Assert.False(animation.Tick(home, .11));
        Assert.Equal(initial, home.SelectionY);

        home.Move(-1);
        Refresh();
        Assert.True(animation.Tick(home, 1));
        Assert.False(animation.Tick(home, 1.31));
        Assert.Equal(initial + 3 * home.Step, home.SelectionY);
    }

    [AvaloniaFact]
    public void DeviceListScrollsOnlyAtTheEdgesAndKeepsDefaultSeparate()
    {
        using var profile = new TestProfile();
        using var host = DesktopHost.Create(new Settings());
        using var theme = new MenuTheme("default");
        var actions = new MenuActions(host.Services.GetRequiredService<Desktop>());
        var devices = new AudioDevicesViewModel();
        void Refresh(double height = 768) => devices.RefreshView(theme, actions, height, devices.Select);

        devices.Open("", []);
        Refresh();
        Assert.Null(devices.Scroll);
        Assert.Empty(devices.Rows);

        devices.Open("", ["A", "B", "C"]);
        Refresh();
        Assert.Null(devices.Scroll);
        Assert.All(devices.Rows, row => Assert.True(row.Height < 60));

        devices.Open("", Enumerable.Range(0, 30).Select(i => $"Output {i}"));
        Refresh();
        int count = devices.Rows.Length;
        Assert.Equal(0, devices.Scroll!.Top);
        Assert.Equal(count / 30d, devices.Scroll.Thumb / devices.Scroll.Height, 6);
        devices.Move(-1);
        Refresh();
        Assert.Equal("Output 29", devices.Rows[^1].Name);
        Assert.Equal(devices.Scroll!.Height, devices.Scroll.Top + devices.Scroll.Thumb, 6);
        devices.Move(-1);
        Refresh();
        Assert.Equal("Output 29", devices.Rows[^1].Name);
        Refresh(585);
        Assert.True(devices.Rows.Length < count);
        Assert.Contains(devices.Rows, row => row.Name == devices.Output);

        devices.HandleKey(Key.R, ctrl: true);
        devices.Move(1);
        Refresh();
        Assert.Equal("Output 0", devices.Rows[0].Name);
        Assert.Equal(0, devices.Scroll!.Top);
    }

    [Fact]
    public void FolderPickerSupportsChangingDrives()
    {
        using var profile = new TestProfile();
        var temp = profile.Temp;

        // Use real folders as extra drives so the same test runs on a one-drive machine.
        string systemRoot = Path.GetPathRoot(temp.FullName)!;
        var second = temp.CreateSubdirectory("Second drive");
        string music = second.CreateSubdirectory("My songs").FullName;
        var settings = JsonSerializer.Deserialize<Settings>("""{"Folders":[]}""")!;

        Assert.True(settings.Folders.Length == 0 && new Settings().Folders.Length == 1, "an empty saved folder list stays empty");

        string[] drives = [systemRoot, second.FullName];
        var picker = new FolderPickerViewModel(settings, systemRoot, () => drives);

        picker.Open();

        Assert.True(picker.Label(2) == ".. (Drives)", "the root offers a drive list");
        picker.Activate(2);
        Assert.True(picker.Count == 2 && picker.Label(0) == systemRoot && picker.Label(1) == second.FullName,
            "clicking the parent at the root shows only drives");
        picker.HandleKey(Key.Back);
        picker.HandleKey(Key.Down);
        picker.HandleKey(Key.Enter);
        Assert.True(picker.Label(3) == music, "open a second drive with the keyboard");

        picker.Activate(3);
        picker.Activate(1);
        Assert.True(settings.Folders.SequenceEqual([music]), "add a song folder on the other drive");
        picker.HandleKey(Key.Back);
        Assert.True(picker.Label(3) == music, "Backspace inside a folder still goes to its parent");

        picker = new FolderPickerViewModel(settings, systemRoot, () => drives);
        picker.Open();
        picker.HandleKey(Key.Back);
        Assert.True(picker.Count == 2 && picker.Hint == "Open drive", "Backspace at the root shows drives");
        picker.Activate(1);
        Assert.True(picker.Label(3) == music && settings.Folders.SequenceEqual([music]),
            "clicking a drive opens it without changing song folders");

        second.Delete(true);
        drives = [systemRoot];
        picker.Open();
        Assert.True(picker.Count == 1 && picker.Label(0) == systemRoot, "recover when a drive is unplugged");
    }

    [Fact]
    public async Task SearchingAndFilteringPreserveTheSelection()
    {
        using var profile = new TestProfile();
        var song = profile.CreateSong().Song;
        var catalog = profile.ScanLibrary();

        var settings = new Settings();
        var browser = new SongBrowser(catalog, settings);

        await browser.RefreshAsync();
        browser.Select(Array.IndexOf(catalog.Songs, song));

        settings.Broken.UnionWith(catalog.Songs.Select(item => item.File));
        Assert.True(browser.PickForAutoplay() == null, "all candidates are flagged");
        settings.Broken.Remove(song.File);
        Assert.True(browser.PickForAutoplay() == song, "only the unflagged chart is eligible");
        settings.Broken.Clear();

        browser.ChangeSort(1);
        await browser.RefreshAsync();
        Assert.True(browser.Selected == song, "sort preserves the selected chart");

        settings.Favorites.Add(song.File);
        browser.ChangeFilter(-1);
        await browser.RefreshAsync();
        Assert.True(browser.Count == 1 && browser.Selected == song, "filter wraps to favorites");

        settings.Broken.Add(song.File);
        Assert.True(browser.PickForAutoplay() == null && browser.Selected == song,
            "autoplay respects the filter and leaves a flagged song selectable by hand");
        settings.Broken.Clear();
        Assert.True(browser.PickForAutoplay() == song, "clearing a flag takes effect immediately");

        browser.MoveFocus(-1);
        browser.Type("Etex\u0301");
        await browser.RefreshAsync();
        Assert.True(browser.Focus == SongBrowser.Row.Songs && browser.Selected == null, "typing focuses the song row");

        Assert.True(browser.PickForAutoplay() == null, "no search results means no autoplay");
        browser.Backspace();
        await browser.RefreshAsync();
        Assert.True(browser.Selected == song, "backspace removes the whole accented character");
        Assert.True(browser.ClearSearchOrFilter(), "first Escape clears search");
        await browser.RefreshAsync();
        Assert.True(browser.Count == 1, "clearing search leaves the filter in place");
        Assert.True(browser.ClearSearchOrFilter(), "second Escape clears the filter");
        await browser.RefreshAsync();
        Assert.True(browser.Count == catalog.Songs.Length && !browser.ClearSearchOrFilter(), "third Escape leaves the browser");
    }

    [AvaloniaFact]
    public void VocalPickerMatchesTheFullCastAndSoloSelectionUsesPersonalColors()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        using var host = DesktopHost.Create(settings);
        using var theme = new MenuTheme("default");
        using var canvas = new Canvas(settings);
        var actions = new MenuActions(host.Services.GetRequiredService<Desktop>());
        File.WriteAllBytes(profile.Audio, []);
        var file = Path.ChangeExtension(profile.Audio, ".ass");
        File.WriteAllText(file, """
            [V4+ Styles]
            Format: Name, PrimaryColour
            Style: Pink,&H006655FF
            [Events]
            Dialogue: 0,0:00:00.00,0:00:03.00,Pink,Robin,0,0,0,,♣ One
            Dialogue: 0,0:00:01.00,0:00:03.00,Pink,Robin,0,0,0,,♣ Another
            Dialogue: 0,0:00:03.00,0:00:06.00,Pink,Viola,0,0,0,,♦ Two
            Dialogue: 0,0:00:04.00,0:00:05.00,Choir,,0,0,0,,Response
            """);
        var choice = new SongSelection(file, null);
        var parts = choice.Chart.Parts;
        var options = settings.Lyrics;
        var styles = new LyricStyles(canvas.Text, options);

        PopupOption[] Names()
        {
            var menu = new VocalSelectionViewModel(choice, options);
            menu.HandleKey(Key.Down, 768);
            menu.RefreshView(theme, actions, 768, i => menu.Choose(i));
            return menu.Parts!.Rows.SelectMany(row => row.Options).ToArray();
        }

        options.SingerColors = SingerStyleMode.Off;
        Assert.All(Names(), o => Assert.Null(o.TextColor));
        options.SingerSymbols = SingerStyleMode.Chart;
        Assert.Equal(["Start", "Robin", "Viola", "Choir", "Quit"], Names().Select(o => o.Title));
        options.Layout = SingerLayout.Combined;
        Assert.Equal(["Start", "♣ Robin", "♦ Viola", "Choir", "Quit"], Names().Select(o => o.Title));
        options.Layout = SingerLayout.Separate;
        options.SingerSymbols = SingerStyleMode.ChartAndGenerated;
        foreach (var mode in new[] { SingerStyleMode.ChartAndGenerated, SingerStyleMode.Chart })
        {
            options.SingerColors = mode;
            var names = Names();
            Assert.Equal(["Start", "Robin", "Viola", "Choir", "Quit"], names.Select(o => o.Title));
            Assert.Null(names[0].TextColor);
            Assert.Null(names[3].TextColor);
            Assert.Null(names[4].TextColor);
            Assert.Equal(LyricStyles.Parse("#FF5566"), names[1].TextColor);
            if (mode == SingerStyleMode.Chart)
                Assert.Null(names[2].TextColor);
            else
            {
                Assert.NotNull(names[2].TextColor);
                Assert.NotEqual(names[1].TextColor, names[2].TextColor);
            }

            var stage = new VocalArrangement(parts, options, styles);
            for (int i = 0; i < 3; i++)
            {
                var solo = new VocalArrangement([parts[i]], options, styles);
                foreach (var phrase in parts[i].Lines)
                {
                    Assert.Equal(names[i + 1].TextColor, stage.Accent(phrase));
                    Assert.Null(solo.Accent(phrase));
                }
            }
        }
    }

    [AvaloniaFact]
    public void VocalPickerKeepsOverlappingLinesTogetherAndChoirSeparate()
    {
        using var profile = new TestProfile();
        using var host = DesktopHost.Create(new Settings());
        using var theme = new MenuTheme("default");
        var actions = new MenuActions(host.Services.GetRequiredService<Desktop>());
        var file = Path.ChangeExtension(profile.Audio, ".ass");
        File.WriteAllBytes(profile.Audio, []);
        File.WriteAllText(file, """
            [Events]
            Comment: 0,0:00:01.00,0:00:04.00,Sample KM [Up],,0,0,0,karaoke,Main
            Comment: 0,0:00:02.00,0:00:03.00,Sample KM [Down],,0,0,0,karaoke,Extra
            Comment: 0,0:00:05.00,0:00:06.00,Sample KM [Choir],,0,0,0,karaoke,Backing
            """);

        var choice = new SongSelection(file, null);
        var menu = new VocalSelectionViewModel(choice);
        PopupViewModel Refresh()
        {
            menu.RefreshView(theme, actions, 768, i => menu.Choose(i));
            return menu.Parts!;
        }

        var popup = Refresh();
        Assert.Equal(["Start", "Main lyrics", "Choir", "Quit"],
            popup.Rows.SelectMany(row => row.Options).Select(option => option.Title));
        menu.HandleKey(Key.Down, 768);
        Assert.Equal("Sing this part", Assert.Single(Refresh().Lines));
        menu.HandleKey(Key.Down, 768);
        Assert.Contains("backing vocals", Assert.Single(Refresh().Lines));
        menu.Choose(1);
        Assert.Equal(["Main", "Extra"], Assert.Single(choice.Voices).Lines.Select(l => l.Notes[0].Text));
        menu.Choose(0);
        Assert.Equal(2, choice.Voices.Length);

        File.WriteAllText(file, """
            [Events]
            Dialogue: 0,0:00:01.00,0:00:05.00,Default,Robin,0,0,0,,One
            Dialogue: 0,0:00:02.00,0:00:05.00,Default,Robin,0,0,0,,Two
            Dialogue: 0,0:00:03.00,0:00:05.00,Default,Robin,0,0,0,,Three
            Dialogue: 0,0:00:01.00,0:00:05.00,Default,Viola,0,0,0,,Four
            """);
        choice.Reload();
        menu = new VocalSelectionViewModel(choice);
        Assert.Equal(["Start", "Robin", "Viola", "Quit"],
            Refresh().Rows.SelectMany(row => row.Options).Select(option => option.Title));
        menu.Choose(1);
        Assert.Equal(3, Assert.Single(choice.Voices).Lines.Length);
    }

    [Fact]
    public void SelectsVocalPartsBeforeStarting()
    {
        using var profile = new TestProfile();
        var song = profile.CreateSong().Song;
        var root = profile.Songs;

        var file = Path.Combine(root, "voices.txt");
        const string solo = """
            #ARTIST:Demo
            #TITLE:Parts
            #AUDIO:back.ogg
            #BPM:120
            P 1
            : 0 16 3 One
            """;

        File.WriteAllText(file, solo + "\nP 2\n: 0 16 4 Two\nE\n");

        var guest = new Request(1, song, "Guest", 120);
        var choice = new SongSelection(file, guest);

        Assert.True(choice.Voices.Length == 2, "part selection starts with all voices");

        var cancel = new VocalSelectionViewModel(choice);

        cancel.HandleKey(Key.Down, 768);
        cancel.HandleKey(Key.Down, 768);
        cancel.HandleKey(Key.Down, 768);
        Assert.True(!cancel.CanAutoStart && cancel.HandleKey(Key.Enter, 768) == VocalSelectionViewModel.Result.Cancel,
            "Quit leaves the guest request unclaimed");

        var duet = new VocalSelectionViewModel(choice);
        Assert.True(duet.Choose(1) == VocalSelectionViewModel.Result.Start && choice.Voices.Single() == choice.Chart.Parts[0],
            "the first singer's row starts the first part");
        Assert.True(duet.Choose(0) == VocalSelectionViewModel.Result.Start && choice.Voices.Length == 2,
            "duet Start includes both voices");

        var menu = new VocalSelectionViewModel(choice);

        Assert.True(menu.CanAutoStart, "unattended duet can start");
        menu.HandleKey(Key.Down, 768);
        menu.HandleKey(Key.Down, 768);
        Assert.True(!menu.CanAutoStart, "wait while choosing a part");
        Assert.True(menu.HandleKey(Key.Enter, 768) == VocalSelectionViewModel.Result.Start, "start a duet part");
        Assert.True(choice.Voices.Single() == choice.Chart.Parts[1], "the second singer is below the first");

        choice.Reload();
        Assert.True(choice.Voices.Single() == choice.Chart.Parts[1], "reload preserves the selected part");
        File.WriteAllText(file, solo + "\nE\n");
        choice.Reload();
        Assert.True(choice.Voices == choice.Chart.Parts && choice.Request == guest, "missing part falls back to all voices");

        File.WriteAllText(file, "#P3:Sam\n#P4:Bea\n" + solo + "\nP 2\n: 0 16 4 Two\nP 3\n: 0 16 5 Three\nP 4\n: 0 16 6 Four\nE\n");
        choice.Reload();
        menu = new VocalSelectionViewModel(choice);
        Assert.True(menu.HandleKey(Key.Enter, 768) == VocalSelectionViewModel.Result.Start && choice.Voices.Length == 4,
            "group Start keeps every voice");
        menu.HandleKey(Key.Down, 768);
        menu.HandleKey(Key.Right, 768);
        menu.HandleKey(Key.Down, 768);
        menu.HandleKey(Key.Enter, 768);
        Assert.True(choice.Voices.Single() == choice.Chart.Parts[3], "group navigation follows the lyric grid");

        // Six singers fit in two columns at 16:9 and three on a short window.
        // Resize between keys without ever drawing a frame.
        var tags = Enumerable.Range(1, 6).Select(i => $"#P{i}:Singer {i}");
        var parts = Enumerable.Range(2, 5).Select(i => $"P {i}\n: 0 16 4 Test");

        File.WriteAllLines(file, [.. tags, solo, .. parts, "E"]);

        int? SelectSecondRow(double height)
        {
            var group = new SongSelection(file, guest);
            var picker = new VocalSelectionViewModel(group);

            picker.HandleKey(Key.Down, 768);
            picker.HandleKey(Key.Down, height);
            picker.HandleKey(Key.Enter, height);

            return group.PartIndex;
        }

        Assert.True(SelectSecondRow(768) == 2, "six singers use two columns at 16:9");
        Assert.True(SelectSecondRow(480) == 3, "vocal navigation uses the resized grid before any draw");

        File.Delete(file);
    }
}
