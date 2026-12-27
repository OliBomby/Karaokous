using static SDL2.SDL;
using Avalonia.Input;
using Karaokous;
using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Common;
using System.Net;
using System.Text;
using System.Text.Json;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
var temp = Directory.CreateTempSubdirectory("karaokous-");
Storage.Home = temp.CreateSubdirectory("profile").FullName;
var root = temp.CreateSubdirectory("songs").FullName;
var main = Path.Combine(root, "sample.txt");
var audio = Path.Combine(root, "back.ogg");
int checks = 0;

try
{
    if (args is ["--benchmark", var directory])
    {
        await LibraryBenchmark.Run(directory);
        return;
    }

    if (args is ["--menus", var menus])
    {
        MenuFrames.Capture(Path.GetFullPath(menus), root);
        return;
    }

    if (args is ["--frames", var output])
    {
        Frames.Capture(Path.GetFullPath(output), temp.FullName);
        return;
    }
    Check(new Settings().Port == 8000, "The guest server defaults to port 8000");
    CheckGuestAddress();
    CheckHomeMenu();
    CheckFolderPicker();
    CheckLyricText();
    CheckGraphics();
    CheckAudioMixer();
    CheckExport();

    // Use real containers and decoder processes with no musical content.
    using (var noise = Media.Ffmpeg("-f", "lavfi", "-i", "anoisesrc=d=3:c=pink:a=0.1", "-ac", "2", "-c:a", "libopus", audio))
    {
        noise.WaitForExit();
        Check(noise.ExitCode == 0, "noise fixture");
    }
    File.WriteAllText(main, """
        #ARTIST:Unit
        #TITLE:Été
        #BPM:120,0
        #GAP:250
        #AUDIO:BACK.ogg
        #LANGUAGE:French
        : 0 4 2 Test
        B 4 60
        : 4 4 3  again
        E
        """);
    var (song, chart) = Charts.Read(main);
    Check(song.Audio.Equals(audio, StringComparison.OrdinalIgnoreCase) && song.Matches("ete") && !song.Matches("no-match"), "Unicode and file lookup");
    var line = chart.Parts.Single().Lines.Single();
    Check(line.Start == .25 && line.End == 1.75 && line.Notes[1].Text == " again", "gap, BPM change and spaces");
    Check(song.Id is > 0 and < 9007199254740992, "safe chart ID");
    Check(Lyrics.Zoom(line.Notes[0], 1, true) == 1.1 && Lyrics.Zoom(line.Notes[0], 1, false) == 1, "progressive highlight");
    Check(Wrap.Rows(line.Notes, [100, 100], 160).Count() == 2, "wrap at a word");
    Check(Wrap.Rows([new(0, .1, "X"), new(.1, 1, " Y")], [100, 100], 160).Count() == 1, "avoid a flashing short row");

    CheckTempoChanges();
    CheckFormats();
    var catalog = new Catalog();
    catalog.Scan([root, root]);
    Check(catalog.Songs.Length == 4, "overlapping roots and malformed file isolation");
    catalog.Scan([root]);
    Check(catalog.Songs.Single(s => s.File == main) == song, "catalog cache round trip");
    CheckBrowser(catalog, song);
    CheckSongSelection(song);
    CheckGuestScheduling(song);
    CheckQueue(song);
    await CheckWeb(catalog, song);
    await CheckMedia(song, chart);
    Console.WriteLine($"Passed {checks} checks.");
}
finally { temp.Delete(true); }

void Check(bool ok, string description)
{
    if (!ok) throw new Exception($"Failed: {description}");
    checks++;
}

void CheckAudioMixer()
{
    // Mix short stereo buffers without a decoder, an SDL device or a clock.
    var settings = JsonSerializer.Deserialize<Settings>("""{"Volume":100,"Suppress":true}""")!;
    var mixer = new AudioMixer(settings, null);
    float[] samples = [1, 1, 1, 0];
    mixer.Mix(samples, [.5f, .5f], level: 1, start: 0, guide: false);
    Check(samples[0] == .0025f && samples[1] == samples[0], "suppress the center before adding vocals");
    Check(samples[2] > 0 && samples[3] == -samples[2], "short vocal stems leave the backing intact");

    settings.MutedVocals = true;
    samples = [1, 1];
    mixer.Mix(samples, [.5f, .5f], level: 1, start: 0, guide: false);
    Check(samples[0] == 0 && samples[1] == 0, "mute the stem independently of suppression");

    var part = new Part("Test", [new Phrase([new Syllable(0, 1, "Test", 33)])]);
    var guide = new AudioMixer(settings, part);
    guide.Mix(samples, [], level: 1, start: 2, guide: true);
    guide.Mix(samples, [], level: 1, start: .1255, guide: true);
    Check(samples[0] > 0 && samples[0] == samples[1], "the guide follows a backward seek");

    settings.Suppress = true;
    Check(settings.MenuVolume == 40, "legacy settings preserve the preview level");
    settings.ChangeVolume(music: true, -2);
    Check(settings.Volume == 90 && settings.MenuVolume == 40, "music volume leaves the menu level alone");
    var muted = JsonSerializer.Deserialize<Settings>("""{"Volume":0}""")!;
    Check(muted.MenuVolume == 0 && muted.ChangeVolume(music: false, -1) == 0, "legacy mute and lower limit");
    Check(muted.ChangeVolume(music: true, 21) == 100 && muted.MenuVolume == 0, "upper limit and separate levels");
    var menu = new AudioMixer(settings, null, AudioMode.Menu);
    samples = Enumerable.Repeat(1f, AudioStream.Rate + 2).ToArray();
    menu.Mix(samples, [], 1, 0, false);
    Check(samples[0] == 0 && Math.Abs(samples[AudioStream.Rate / 2] - .2) < .001 &&
        Math.Abs(samples[^1] - .4) < .001, "menu fades in at preview volume without vocal suppression");
}

void CheckLyricText()
{
    Syllable[] Notes(params string[] pieces) =>
        pieces.Select((text, i) => new Syllable(i, i + 1, text, i + 10)).ToArray();

    var notes = Notes("M", "о", "", "on", " С", "afé", " 🌙 Noёl!");
    var display = LyricText.ForDisplay(notes);
    Check(display.SequenceEqual(Notes("M", "o", "", "on", " C", "afé", " 🌙 Noël!")),
        "repair across notes without changing timing, pitch or empty syllables");
    Check(notes[1].Text == "\u043e" && notes[4].Text == " \u0421", "preserve original chart text");

    var unchanged = Notes("СОС мир ", "ЯзыкA ", "歌оx ", "αоx ", "о-hey ", "сосна");
    Check(LyricText.ForDisplay(unchanged) == unchanged,
        "leave Cyrillic words, other scripts and punctuation boundaries alone");

    var letters = Notes("zАӒВСЕЁНІЇЈКМОӦРЅТХаӓсеёіїјоӧрѕху");
    Check(LyricText.ForDisplay(letters).Single().Text == "zAÄBCEËHIÏJKMOÖPSTXaäceëiïjoöpsxy",
        "all 32 visual equivalents from Performous");
    Check(LyricText.ForDisplay(Notes("É", "о")).Last().Text == "o", "recognize accented Latin letters");
}

void CheckGuestAddress()
{
    const string local = "127.0.0.1:8000";
    var adapters = new[] { "127.0.0.1", "169.254.12.3", "::1", "192.168.1.23" }.Select(IPAddress.Parse);
    Check(adapters.First(GuestAddress.IsLanAddress).ToString() == "192.168.1.23",
        "ignore a disconnected adapter before the Wi-Fi address");
    Check(GuestAddress.For(new Settings()).Text == local, "local-only server stays on loopback");
    var lan = new GuestAddress("192.0.2.1:8001", "");
    Check(lan.CanScan && lan.Text == "192.0.2.1:8001" && lan.Url == "http://192.0.2.1:8001",
        "show the actual port and encode a complete address");

    var proxy = new GuestAddress(local, " https://karaoke.example/room ");
    Check(proxy.CanScan && proxy.Text == proxy.Url && proxy.Url == "https://karaoke.example/room",
        "an event address can point to a local listener");

    foreach (string url in new[] { "", "http://localhost:8000", "http://[::1]/", "bad url", "file:///songs" })
        Check(!new GuestAddress(local, url).CanScan, $"text only for '{url}'");
}

void CheckHomeMenu()
{
    string? action = null;
    var home = new HomeViewModel(
        () => action = "perform",
        () => action = "playlist",
        () => action = "configure",
        () => action = "quit");

    foreach (string expected in new[] { "perform", "playlist", "configure", "quit", "perform" })
    {
        home.HandleKey(Key.Enter);
        Check(action == expected, $"home selects {expected}");
        home.HandleKey(Key.Down);
    }

    home.HandleKey(Key.Escape);
    Check(action == "quit", "Escape exits from any home item");
}

void CheckFolderPicker()
{
    // Use real folders as extra drives so the same test runs on a one-drive machine.
    string systemRoot = Path.GetPathRoot(temp.FullName)!;
    var second = temp.CreateSubdirectory("Second drive");
    string music = second.CreateSubdirectory("My songs").FullName;
    var settings = JsonSerializer.Deserialize<Settings>("""{"Folders":[]}""")!;
    Check(settings.Folders.Length == 0 && new Settings().Folders.Length == 1, "an empty saved folder list stays empty");
    string[] drives = [systemRoot, second.FullName];
    var picker = new FolderPickerViewModel(settings, systemRoot, () => drives);
    picker.Open();

    Check(picker.Label(2) == ".. (Drives)", "the root offers a drive list");
    picker.Activate(2);
    Check(picker.Count == 2 && picker.Label(0) == systemRoot && picker.Label(1) == second.FullName,
        "clicking the parent at the root shows only drives");
    picker.HandleKey(Key.Back);
    picker.HandleKey(Key.Down);
    picker.HandleKey(Key.Enter);
    Check(picker.Label(3) == music, "open a second drive with the keyboard");

    picker.Activate(3);
    picker.Activate(1);
    Check(settings.Folders.SequenceEqual([music]), "add a song folder on the other drive");
    picker.HandleKey(Key.Back);
    Check(picker.Label(3) == music, "Backspace inside a folder still goes to its parent");

    picker = new FolderPickerViewModel(settings, systemRoot, () => drives);
    picker.Open();
    picker.HandleKey(Key.Back);
    Check(picker.Count == 2 && picker.Hint == "Open drive", "Backspace at the root shows drives");
    picker.Activate(1);
    Check(picker.Label(3) == music && settings.Folders.SequenceEqual([music]),
        "clicking a drive opens it without changing song folders");

    second.Delete(true);
    drives = [systemRoot];
    picker.Open();
    Check(picker.Count == 1 && picker.Label(0) == systemRoot, "recover when a drive is unplugged");
}

void CheckBrowser(Catalog catalog, Song song)
{
    var settings = new Settings();
    var browser = new SongBrowser(catalog, settings);
    browser.Refresh();
    browser.Select(Array.IndexOf(catalog.Songs, song));

    settings.Broken.UnionWith(catalog.Songs.Select(item => item.File));
    Check(browser.PickForAutoplay() == null, "all candidates are flagged");
    settings.Broken.Remove(song.File);
    Check(browser.PickForAutoplay() == song, "only the unflagged chart is eligible");
    settings.Broken.Clear();

    browser.ChangeSort(1);
    browser.Refresh();
    Check(browser.Selected == song, "sort preserves the selected chart");

    settings.Favorites.Add(song.File);
    browser.ChangeFilter(-1);
    browser.Refresh();
    Check(browser.Count == 1 && browser.Selected == song, "filter wraps to favorites");

    settings.Broken.Add(song.File);
    Check(browser.PickForAutoplay() == null && browser.Selected == song,
        "autoplay respects the filter and leaves a flagged song selectable by hand");
    settings.Broken.Clear();
    Check(browser.PickForAutoplay() == song, "clearing a flag takes effect immediately");

    browser.MoveFocus(-1);
    browser.Type("Etex\u0301");
    browser.Refresh();
    Check(browser.Focus == SongBrowser.Row.Songs && browser.Selected == null, "typing focuses the song row");

    Check(browser.PickForAutoplay() == null, "no search results means no autoplay");
    browser.Backspace();
    browser.Refresh();
    Check(browser.Selected == song, "backspace removes the whole accented character");
    Check(browser.ClearSearchOrFilter(), "first Escape clears search");
    browser.Refresh();
    Check(browser.Count == 1, "clearing search leaves the filter in place");
    Check(browser.ClearSearchOrFilter(), "second Escape clears the filter");
    browser.Refresh();
    Check(browser.Count == catalog.Songs.Length && !browser.ClearSearchOrFilter(), "third Escape leaves the browser");
}

void CheckVideoBlur(Canvas canvas, TestSurface surface)
{
    // Independent horizontal and vertical steps reveal both filter passes.
    byte[] frame = new byte[128 * 72 * 4];
    for (int i = 0; i < 128 * 72; i++)
    {
        frame[4 * i] = (byte)(i % 128 < 64 ? 255 : 0);
        frame[4 * i + 2] = (byte)(i / 128 < 36 ? 255 : 0);
    }

    byte[] thumbnail = new byte[32 * 18 * 4];
    VideoBlur.Thumbnail(frame, 128, 72, thumbnail);
    int center = (9 * 32 + 16) * 4;
    Check(thumbnail[..4] is [137, 0, 137, 255] && thumbnail[^4..] is [0, 0, 0, 255],
        "video bars clamp the edges and retain a quarter of the light");
    Check(thumbnail[center..(center + 4)] is [39, 0, 39, 255], "both blur axes preserve separate color channels");

    VideoBlur.Thumbnail([3, 91, 187, 255], 1, 1, thumbnail);
    Check(thumbnail.Chunk(4).All(pixel => pixel is [1, 45, 99, 255]), "tiny video frames replace the entire blur");

    // A red horizontal ramp and blue vertical ramp let us read the crop
    // from the top left pixel. Stretching would leave both near zero.
    for (int i = 0; i < 128 * 72; i++)
    {
        frame[4 * i] = (byte)(i / 128 * 255 / 71);
        frame[4 * i + 2] = (byte)(i % 128 * 255 / 127);
    }

    SkiaSharp.SKColor Corner(double aspect)
    {
        using var blur = new VideoBlur();
        blur.Update(frame, 128, 72);
        surface.Resize(320, 180);
        surface.Begin();
        canvas.Background(blur.Image, displayAspect: aspect);
        canvas.End();
        return surface.Bitmap.GetPixel(0, 0);
    }

    Check(Corner(1) is { Red: < 8, Blue: > 20 }, "pillarbox blur crops vertically");
    Check(Corner(3.2) is { Red: > 20, Blue: < 8 }, "letterbox blur crops horizontally");
}

void CheckStageScene(Canvas canvas)
{
    using var pixels = new SkiaSharp.SKBitmap(320, 180);
    using var target = new SkiaSharp.SKCanvas(pixels);
    int paints = 0;
    var active = canvas.CreateScene(() =>
    {
        paints++;
        canvas.RequestAnimationFrame();
    });

    Check(active.Paint(target, 320, 180), "a playing scene schedules another frame");
    var paused = canvas.CreateScene(() => paints++);
    Check(!active.Paint(target, 320, 180) && paints == 1, "ignore a queued paint of the old scene");
    Check(!paused.Paint(target, 320, 180) && paints == 2, "draw a still scene once");
    canvas.ClearImages();
    Check(!paused.Paint(target, 320, 180) && paints == 2, "close the scene before clearing its resources");
}

// Use an offscreen Skia canvas even on a desktop with no display.
void CheckGraphics()
{
    SDL_SetMainReady();
    Check(SDL_Init(0) == 0, "windowless SDL initialization");
    try
    {
        using var canvas = new Canvas(new());
        using var surface = new TestSurface(canvas);
        surface.Begin();
        if (Directory.Exists(Path.Combine(AppContext.BaseDirectory, "menu")))
        {
            Check(MenuArt.Names.All(name => canvas.Image(name) != null), "packaged menu artwork");
            Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Svg.Skia"),
                "bundled menu loads without the SVG parser");
        }

        var overlay = canvas.Image("sing_bg_top.svg");
        Check(overlay is { Width: > 0 }, "theme SVG");
        canvas.Background(overlay);
        Check(canvas.Text.Label("songs_song", "Karaokous", 50, 50) > 0, "theme font and text layout");
        var png = Path.Combine(temp.FullName, "stage.png");
        surface.Screenshot(png);
        canvas.End();
        Check(canvas.Image(png) is { Width: Canvas.Width, Height: 768 }, "PNG render and reload");

        // A word split over three notes must measure and draw identically
        // when the middle note contains a Cyrillic lookalike.
        byte[] RenderWord(string middle)
        {
            Syllable[] notes = [new(1, 2, "M"), new(2, 3, middle), new(3, 5, "on")];
            var part = new Part("Voice", [new Phrase(notes)]);
            using var lyrics = new Lyrics(canvas, [part], new Settings());
            surface.Begin();
            lyrics.Draw(1.3);
            surface.Screenshot(png);
            canvas.End();
            return File.ReadAllBytes(png);
        }
        Check(RenderWord("o").SequenceEqual(RenderWord("\u043e")), "mixed-script lyric pixels");

        // A short syllable should keep moving when a frame changes its
        // width by much less than one physical pixel.
        var glyph = canvas.Text.Raster("a", canvas.Text.StyleFor("sing_lyricscurrent"), true);
        surface.Resize(200, 120);
        var frames = new HashSet<string>();
        for (int i = 0; i < 12; i++)
        {
            surface.Begin();
            canvas.Text.Draw(glyph, 683, 410, 4 + .01 * i);
            var pixels = surface.Bitmap.GetPixelSpan();
            frames.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels)));
            canvas.End();
        }
        Check(frames.Count == 12, "fractional lyric growth produces distinct frames");
        surface.Resize(Canvas.Width, 768);

        // At 60 Hz a four-minute song moves just over two pixels per
        // second on this bar. The clock text stays fixed during the test.
        using (var stage = new StageView(canvas, new Settings(), new Song("", "Test", "Progress", "")))
        {
            var buffer = surface.Bitmap;
            string Progress(double time)
            {
                surface.Begin();
                stage.DrawClock(time, 240);
                canvas.End();
                var bar = buffer.GetPixelSpan()[..(buffer.RowBytes * 44)];
                return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bar));
            }

            var steps = Enumerable.Range(0, 30).Select(i => Progress(80.25 + i / 60d)).ToArray();
            int distinct = steps.Distinct().Count();
            Check(distinct == steps.Length, $"fractional song progress ({distinct}/30 distinct frames)");
            Check(Progress(80.25) == steps[0] && Progress(80.25) == steps[0], "seeking back and pausing keep the bar still");
        }

        // A counter (the hole in a letter) must reveal the background.
        surface.Begin(new SkiaSharp.SKColor(21, 64, 106));
        canvas.Text.Label("mainmenu_option_selected", "Perform", 205, 246, scale: 3);
        surface.Screenshot(png);
        canvas.End();
        using var frame = SkiaSharp.SKBitmap.Decode(png);
        var background = frame.GetPixel(0, 0);
        Check(frame.GetPixel(240, 240).Red > 200, "menu letters keep their white fill");
        Check(frame.GetPixel(256, 228) == background, "P counter is transparent");
        Check(frame.GetPixel(337, 235) == background, "e counter is transparent");
        Check(frame.GetPixel(542, 246) == background, "o counter is transparent");

        string theme = Path.Combine(Storage.Home, "themes", "default");
        Directory.CreateDirectory(theme);
        File.WriteAllText(Path.Combine(theme, "logo.svg"), """
            <svg xmlns="http://www.w3.org/2000/svg" width="72" height="36">
              <rect width="72" height="36" fill="red"/>
            </svg>
            """);
        canvas.ClearImages();
        Check(canvas.Image("logo.svg") is { Width: 108, Height: 54 }, "user SVG overrides bundled menu art");

        // One third of a revolution moves red towards blue. Neutral gray stays put.
        using var colors = new SkiaSharp.SKBitmap(2, 1);
        colors.SetPixel(0, 0, SkiaSharp.SKColors.Red);
        colors.SetPixel(1, 0, SkiaSharp.SKColors.Gray);
        using var rotated = MenuBackground.Shade(colors, 6667);
        using var repeated = MenuBackground.Shade(colors, 26667);
        Check(rotated.GetPixel(0, 0).Blue > 250 && rotated.GetPixel(0, 0).Red < 5, "RGB rotation direction");
        Check(rotated.GetPixel(1, 0) == SkiaSharp.SKColors.Gray, "tint preserves gray");
        Check(rotated.GetPixel(0, 0) == repeated.GetPixel(0, 0), "20-second tint loop");
        CheckVideoBlur(canvas, surface);
        CheckStageScene(canvas);
    }
    finally { SDL_Quit(); }
}

void CheckTempoChanges()
{
    var part = UltraStar.Read("""
        #BPM:120
        #GAP:250
        B 12 240,0
        B 4 60
        : 0 2 0 Before
        : 2 12 0  across
        : 16 4 0  after
        E
        """, new()).Parts.Single();
    var notes = part.Lines.Single().Notes;
    Check(notes[0].Start == .25 && notes[0].End == .5, "earlier notes ignore later tempo changes");
    Check(notes[1].Start == .5 && notes[1].End == 2.875, "held syllable spans two tempo changes");
    Check(notes[2].Start == 3 && notes[2].End == 3.25, "tempo changes accumulate elapsed seconds once");

    var duet = UltraStar.Read("""
        #BPM:120
        #GAP:500
        B 0 60
        : 4 8 9 First
        B 8 120
        P2
        : 4 2 9 Second
        E
        """, new()).Parts;
    Check(duet[0].Lines[0].Start == 1.5 && duet[0].Lines[0].End == 3 && duet[1].Lines[0].Start == 1,
        "an inline change can split a note and each singer restarts at the header tempo");

    var shared = UltraStar.Read("""
        #BPM:120
        B 4 60
        P1
        : 8 4 3 First
        P2
        : 8 4 4 Second
        E
        """, new()).Parts;
    Check(shared.All(part => part.Lines[0].Start == 1.5), "both singers see changes before the first P marker");

    var relative = UltraStar.Read("""
        #BPM:120
        #GAP:500
        #RELATIVE:YES
        : 2 2 8 First
        - 4 6
        B 8 60
        * 2 2 10 Second
        E
        """, new()).Parts.Single().Lines;
    Check(relative[1].Start == 2 && relative[1].End == 2.5, "relative notes use absolute BPM ticks");

    var map = new TempoMap(120, .25, ["B 4 60", "B 12 240"]);
    Check(map.Time(16) == 3 && map.Time(2) == .5 && map.Time(4) == .75,
        "looking up a tempo after a backward seek is independent of play order");
}

void CheckFormats()
{
    File.WriteAllText(Path.Combine(root, "readme.txt"), "not a chart");
    var duet = Path.Combine(root, "duet.txt");
    File.WriteAllText(duet, """
        #ARTIST:A
        #TITLE:Duo
        #BPM:120
        #P1:One
        #P2:Two
        P 1
        : 0 8 4 一
        P 2
        : 8 8 4 二
        P 3
        : 16 8 6 Together
        E
        """);
    var parts = Charts.Read(duet).Chart.Parts;
    Check(parts.Length == 2 && parts.All(p => p.Lines.Length == 2), "duet shared line");
    Check(parts[0].Name == "One" && parts[1].Lines[0].Notes[0].Text == "二", "part identity");

    var xml = Path.Combine(root, "song.xml");
    File.WriteAllText(xml, """
        <!-- ARTIST:Studio --><!-- TITLE:Lines -->
        <MELODY Tempo="120" Resolution="Semiquaver" xmlns="urn:melody">
          <SENTENCE Part="Verse">
            <NOTE Duration="4" MidiNote="0"/>
            <NOTE Duration="4" MidiNote="60" Lyric="Word"/>
          </SENTENCE>
        </MELODY>
        """);
    var parsed = Charts.Read(xml);
    Check(parsed.Chart.Sections.Single() == 0 && parsed.Chart.Parts.Single().Lines[0].Start == .5, "SingStar rests and sections");

    var ini = Path.Combine(root, "song.ini");
    File.WriteAllText(ini, "[song]\nname = Chart\nartist = Artist\npreview_start_time = 1500");
    var midi = new MidiFile(new TrackChunk(), new TrackChunk(new SequenceTrackNameEvent("PART VOCALS"),
        new LyricEvent("Test"), new NoteOnEvent((SevenBitNumber)60, (SevenBitNumber)96),
        new NoteOffEvent((SevenBitNumber)60, (SevenBitNumber)0) { DeltaTime = 96 }));
    midi.Write(Path.Combine(root, "notes.mid"));
    var vocal = Charts.Read(ini);
    Check(vocal.Song.Preview == 1.5 && vocal.Chart.Parts.Single().Lines[0].Notes[0].Text == "Test ", "MIDI note at tick zero");
}

void CheckSongSelection(Song song)
{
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
    Check(choice.Voices.Length == 2, "part selection starts with all voices");
    var cancel = new VocalSelectionViewModel(choice);
    cancel.HandleKey(Key.Down, 768);
    cancel.HandleKey(Key.Down, 768);
    Check(!cancel.CanAutoStart && cancel.HandleKey(Key.Enter, 768) == VocalSelectionViewModel.Result.Cancel,
        "Quit leaves the guest request unclaimed");

    var menu = new VocalSelectionViewModel(choice);
    Check(menu.CanAutoStart, "unattended duet can start");
    menu.HandleKey(Key.Down, 768);
    menu.HandleKey(Key.Left, 768);
    Check(!menu.CanAutoStart, "wait while choosing a part");
    Check(menu.HandleKey(Key.Enter, 768) == VocalSelectionViewModel.Result.Start, "start a duet part");
    Check(choice.Voices.Single() == choice.Chart.Parts[1], "part selection wraps to the last singer");

    choice.Reload();
    Check(choice.Voices.Single() == choice.Chart.Parts[1], "reload preserves the selected part");
    File.WriteAllText(file, solo + "\nE\n");
    choice.Reload();
    Check(choice.Voices == choice.Chart.Parts && choice.Request == guest, "missing part falls back to all voices");

    File.WriteAllText(file, "#P3:Sam\n#P4:Bea\n" + solo + "\nP 2\n: 0 16 4 Two\nP 3\n: 0 16 5 Three\nP 4\n: 0 16 6 Four\nE\n");
    choice.Reload();
    menu = new VocalSelectionViewModel(choice);
    Check(menu.HandleKey(Key.Enter, 768) == VocalSelectionViewModel.Result.Start && choice.Voices.Length == 4,
        "group Start keeps every voice");
    menu.HandleKey(Key.Down, 768);
    menu.HandleKey(Key.Right, 768);
    menu.HandleKey(Key.Down, 768);
    menu.HandleKey(Key.Enter, 768);
    Check(choice.Voices.Single() == choice.Chart.Parts[3], "group navigation follows the lyric grid");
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

    Check(SelectSecondRow(768) == 2, "six singers use two columns at 16:9");
    Check(SelectSecondRow(480) == 3, "vocal navigation uses the resized grid before any draw");

    File.Delete(file);
}

void CheckGuestScheduling(Song song)
{
    var scheduler = new GuestScheduler();
    List<Request> requests =
    [
        new(1, song, "Alex", 120), // already confirmed
        new(2, song, "Alex", 30),
        new(3, song, null, 45),    // the host holds this slot
        new(4, song, "Bea", 90),
        new(5, song, "Chris", 30),
        new(6, song, " bea ", 10),
        new(7, song, "Dana", 180)
    ];

    scheduler.Arrange(requests, confirmedCount: 1, currentSinger: "CHRIS", remainingSeconds: 60);
    long[] expected = [1, 4, 3, 7, 5, 6, 2];
    Check(requests.Select(r => r.Id).SequenceEqual(expected),
        "first turns, host slots, promised turns and per-singer order");
    scheduler.Arrange(requests, 1, "CHRIS", 60);
    Check(requests.Select(r => r.Id).SequenceEqual(expected), "forecasting twice leaves the order intact");

    // A previous forecast alone cannot push a guest behind a first-time singer.
    List<Request> tied = [new(9, song, "New", 60), new(8, song, "Alex", 60.0001)];
    scheduler.Arrange(tied, 0, null, 0);
    Check(tied[0].Id == 8, "request ID decides a tie within a millisecond");
    scheduler.RecordSingingTime("ALEX", 15, tied);
    scheduler.Arrange(tied, 0, null, 0);
    Check(tied[0].Id == 9, "actual singing time changes future priority");

    Check(GuestScheduler.CountConfirmed(tied, 45, 15, 2) == 2, "include a turn starting exactly at the horizon");
    Check(GuestScheduler.CountConfirmed(tied, 45.01, 15, 2) == 1, "include the inter-song delay in confirmations");
}

void CheckQueue(Song song)
{
    var settings = new Settings { Horizon = 0, Timeout = 10 };
    var q = new Playlist(settings);
    q.Add(song, 120, "Alex");
    q.Add(song, 120, " alex ");
    q.Add(song, 160, "Bea");
    var rows = q.Snapshot();
    Check(rows[1].Entry.Name == "Bea" && rows[2].StartsIn == 300, "first turns, timeout and name folding");
    Check(q.Edit(0, rows[1].Entry.Id) == null, "stale move rejected");
    q.Add(song, 50);
    Check(q.Snapshot()[0].Confirmed && q.Snapshot()[0].Entry.Name == null, "host priority");
    var restored = new Playlist(settings);
    restored.Restore([song]);
    Check(restored.Snapshot().SequenceEqual(q.Snapshot()), "queue persistence");
    var host = q.Snapshot()[0].Entry;
    q.Edit(0, host.Id);
    Check(!q.Start(host, 50) && q.Count == 3, "cancel while choosing parts");
    Check(q.Start(rows[0].Entry, 120) && q.Count == 2, "claim exactly once");
    settings.Horizon = 1;
    q.Progress(50, .5);
    Check(q.Snapshot()[0] is { StartsIn: 60, Confirmed: true }, "inclusive confirmation horizon");
    q.Finish();
    settings.Horizon = 61;
    q.Reconsider();
    Check(q.Snapshot().All(x => x.Confirmed), "confirm all");

    var menu = new PlaylistViewModel(q);
    var first = q.Snapshot()[0].Entry;
    menu.HandleKey(Key.Down, ctrl: true);
    Check(menu.Index == 1 && q.Snapshot()[1].Entry == first, "playlist cursor follows a moved entry");

    q.Edit(1, first.Id);
    menu.HandleKey(Key.Enter, ctrl: false);
    Check(menu.Index == 0, "selection stays in bounds after a phone cancels a request");

    Check(PlaylistViewModel.StartTime(new(first, 3723, false)) == "~1:02:03", "tentative playlist hour");
    Check(PlaylistViewModel.StartTime(new(first, 63, true)) == "01:03", "confirmed playlist minute");
    CheckPlaylistActions(q, song);
}

void CheckPlaylistActions(Playlist queue, Song song)
{
    var menu = new PlaylistViewModel(queue);
    PlaylistViewModel.Result Press(Key key) => menu.HandleKey(key, ctrl: false);

    queue.Clear();
    queue.Add(song, 90, "Alex");
    queue.Add(song, 90, "Bea");
    var first = queue.Snapshot()[0].Entry;
    Check(queue.Snapshot(limit: 1).Single().Entry == first, "preview only reads the requested number of rows");
    Press(Key.Right);
    Press(Key.Down); // Remove
    queue.Edit(0, first.Id, 1);
    Press(Key.Enter);
    Check(queue.Snapshot().Single().Entry.Name == "Bea", "popup follows a request moved from a phone");

    Press(Key.Right);
    Press(Key.Down);
    queue.Edit(0, queue.Snapshot()[0].Entry.Id);
    queue.Add(song, 100, "Chris");
    Press(Key.Enter);
    Check(queue.Snapshot().Single().Entry.Name == "Chris", "popup cannot remove a replacement request");

    Press(Key.Left);
    Check(menu.HasPopup && !Press(Key.Escape).Browse && !menu.HasPopup, "dismiss options in place");
    Check(Press(Key.Enter).Play?.Name == "Chris", "Enter still plays the highlighted request");
    Press(Key.Down);
    Press(Key.Enter);
    Check(menu.HasPopup, "activate View more options");
    Press(Key.Down);
    Press(Key.Down);
    Press(Key.Down);
    Check(Press(Key.Enter).Browse && queue.Count == 0, "clear and exit");

    var restored = new Playlist(new Settings());
    restored.Restore([song]);
    Check(restored.Count == 0, "cleared playlist stays empty on restart");
}

async Task CheckWeb(Catalog library, Song song)
{
    var settings = new Settings { Port = 0 };
    var q = new Playlist(settings);
    await using var app = Remote.Start(settings, library, q);
    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

    async Task<JsonElement> Get(string path) => JsonSerializer.Deserialize<JsonElement>(await client.GetStringAsync(path));
    async Task Post(string action, object data, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var content = new StringContent(JsonSerializer.Serialize(data), Encoding.UTF8, "application/x-www-form-urlencoded");
        using var response = await client.PostAsync("/api/" + action, content);
        Check(response.StatusCode == expected, $"{action} expected {expected}, got {response.StatusCode}");
    }

    var home = await client.GetStringAsync("/");
    Check(home.Contains("<title>Karaokous</title>"), "phone landing page title");
    Check((await client.GetStringAsync("/search.js")).Contains("typeahead"), "script alias");
    Check((await Get("/api/language")).ValueKind == JsonValueKind.Object, "phone localization");
    Check((await client.GetAsync("/settings.json")).StatusCode == HttpStatusCode.NotFound, "profile outside web root");
    var songs = await Get("/api/getDataBase.json?sort=title");
    Check(songs.GetArrayLength() == 4 && !songs.GetRawText().Contains(root), "library hides paths");
    await Post("search", new { query = "été" });
    await Post("add", new { ChartId = song.Id, RequestedBy = " " }, HttpStatusCode.BadRequest);
    await Post("add", new { ChartId = song.Id, RequestedBy = "A" });
    await Post("add", new { ChartId = song.Id, RequestedBy = "B" });
    var playlist = await Get("/api/getCurrentPlaylist.json");
    Check(playlist[0].GetProperty("RequestedBy").GetString() == "A", "request identity");
    var id = playlist[0].GetProperty("EntryId").GetInt64();
    await Post("setposition", new { songId = 0, entryId = id, position = 1 });
    await Post("remove", new { songId = 0, entryId = id }, HttpStatusCode.Conflict);
    await Post("remove", new { songId = 1, entryId = id });
    Check(q.Snapshot().Single().Entry.Name == "B", "duplicate removal");
    await app.StopAsync();
}

async Task CheckMedia(Song song, Chart chart)
{
    Check(Math.Abs(Media.Duration(song) - 3) < .02, "real duration");
    var duplicate = Path.Combine(temp.FullName, "dates.flac");
    using (var encode = Media.Ffmpeg("-f", "lavfi", "-i", "anullsrc=d=1",
        "-metadata", "DATE=2001", "-metadata", "DATX=2002", duplicate))
    {
        await encode.WaitForExitAsync();
        Check(encode.ExitCode == 0, "metadata fixture");
    }
    // FFmpeg merges repeated tags at write time. Give the second comment
    // the same name after encoding so the file contains both DATE fields.
    var bytes = File.ReadAllBytes(duplicate);
    int tag = bytes.AsSpan().IndexOf("DATX="u8);
    "DATE="u8.CopyTo(bytes.AsSpan(tag));
    File.WriteAllBytes(duplicate, bytes);
    Check(Media.Probe(duplicate).Duration == 1 && Loudness.Gain(duplicate) == 1,
        "repeated DATE tags allow preview and loudness lookup");

    var level = Loudness.Measure(audio, default);
    Check(level.Peak > 0 && level.Peak * level.Factor <= 1.00001, "peak-limited gain");
    var alternate = Path.Combine(root, "off-vocal.ogg");
    File.Copy(audio, alternate);
    var mix = await Separator.Generate(song, false, _ => { }, default);
    var copy = Path.ChangeExtension(main, "off-vocal.txt");
    Check(mix == alternate && Charts.Read(copy).Song.Audio == mix, "reuse alternate without a model");
    var offVocal = Charts.Read(copy).Song;
    Check(Media.Mixes(offVocal).Contains(audio), "an off-vocal chart finds its original by chart name");
    File.WriteAllText(copy, "user-owned");
    await Separator.Generate(song, true, _ => { }, default);
    Check(File.ReadAllText(copy) == "user-owned", "preserve existing chart");
    using (var worker = Media.Start("karaokous-separate", [], errors: true))
    {
        var message = await worker.StandardError.ReadToEndAsync();
        await worker.WaitForExitAsync();
        Check(worker.ExitCode != 0 && message.Contains("--separate"), "native worker starts and checks arguments");
    }

    SDL_SetHint("SDL_AUDIODRIVER", "dummy");
    Check(SDL_Init(SDL_INIT_AUDIO) == 0, "test audio device");
    try
    {
        string? themeTrack = Assets.Find("default", "menu.ogg");
        Check(themeTrack != null && Assets.Find("dark-green", "menu.ogg") == themeTrack,
            "themes without menu music inherit the default track");
        using (var menu = AudioPlayer.PlayMenuMusic(new Settings(), themeTrack!))
        {
            await Task.Delay(500);
            Check(menu.Position > 0 && menu.Error == null, "bundled menu music reaches the audio device");
        }

        using (var reverse = new AudioPlayer(new(), offVocal, chart.Parts[0], 0))
        {
            Check(reverse.CycleMix() == "back.ogg", "switch from off-vocal to original");
            await Task.Delay(500);
            Check(reverse.Position > 0 && reverse.Error == null && reverse.CycleMix() == "off-vocal.ogg",
                "return to off-vocal without restarting");
        }

        using var player = new AudioPlayer(new(), song, chart.Parts[0], 0);
        await Task.Delay(500);
        player.Pause(true);
        var position = player.Position;
        await Task.Delay(120);
        Check(position > 0 && position == player.Position, "pause freezes clock");
        Check(player.CycleMix() == "off-vocal.ogg" && position == player.Position, "switch without clearing clock");
        player.Seek(1.25);
        player.Pause(false);
        await Task.Delay(500);
        Check(player.Position > 1.25 && player.Error == null, "seek and resume");
        player.CycleMix();
        await Task.Delay(500);
        Check(player.Position > 1.75 && player.Error == null, "switch while playing");
    }
    finally { SDL_Quit(); }

    var generated = Path.ChangeExtension(audio, "off-vocal.ogg");
    File.Move(alternate, generated);
    Check(Media.Mixes(song with { Audio = generated }).Contains(audio),
        "a named instrumental finds the original even without a companion chart");

    // Only the disposable fixture is tagged.
    Loudness.Analyze([song], new Settings { WriteTags = true }, default);
    Check(Loudness.Measure(audio, default).Tagged, "ReplayGain read-back");
}
void CheckExport()
{
    // One impulse per channel catches lost leading samples, drift and channel swaps.
    var raw = Path.Combine(temp.FullName, "impulses.f32");
    var encoded = Path.Combine(temp.FullName, "export.ogg");
    var samples = new float[44100 * 2];
    samples[2 * 100] = 0.8f;
    samples[2 * 43000 + 1] = 0.8f;
    File.WriteAllBytes(raw, System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan()));

    Vorbis.Encode(raw, encoded, new(0, -2, .8, true), default);
    Check(Math.Abs(Media.Probe(encoded).Duration - 1) < .00001, "Vorbis duration");
    Check(Loudness.Measure(encoded, default) is { Tagged: true, Db: -2, Peak: .8 }, "Vorbis export tags");

    using var decoder = Media.Ffmpeg("-i", encoded, "-f", "f32le", "pipe:1");
    using var data = new MemoryStream();
    decoder.StandardOutput.BaseStream.CopyTo(data);
    decoder.WaitForExit();
    var decoded = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(data.ToArray()).ToArray();
    int Peak(int channel) => Enumerable.Range(0, decoded.Length / 2)
        .MaxBy(frame => Math.Abs(decoded[frame * 2 + channel]));
    Check(decoder.ExitCode == 0 && Peak(0) == 100 && Peak(1) == 43000, "Vorbis sample alignment");
}
