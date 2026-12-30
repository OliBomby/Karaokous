using System.Text.Json.Serialization;

namespace Karaokous;

/// <summary>
/// Selects how unused space around a video is filled. Numeric values are stored in
/// settings.json.
/// </summary>
internal enum VideoBars { Black = 0, Background = 1, Darkened = 2, Blurred = 3 }

/// <summary>Which syllables rise before their cue.</summary>
internal enum LyricJumpMode { Off = 0, GapsOnly = 1, EverySyllable = 2 }

/// <summary>
/// Holds the active profile's preferences and per-chart adjustments shared by the desktop and
/// player.
/// </summary>
internal sealed class Settings : IJsonOnDeserialized
{
    public string Theme { get; set; } = "default";
    public string[] Folders { get; set; } = [Path.Combine(Storage.UserProfile, "Songs")];
    public bool ShowHiddenFolders { get; set; }
    public SongSource BrowserSource
    {
        get;
        set => field = Enum.IsDefined(value) ? value : SongSource.Local;
    } = SongSource.Local;

    /// <summary>Extra roots for a one-off --play launch. Only the user's configured paths are saved.</summary>
    [JsonIgnore] public string[] PlaybackFolders { get; set; } = [];
    [JsonIgnore]
    public string[] ScanFolders => PlaybackFolders.Length == 0
        ? Folders : Folders.Union(PlaybackFolders).ToArray();

    public string Output { get; set; } = "";

    /// <summary>Clamps the performance volume to a percentage from 0 to 100.</summary>
    public int Volume { get; set => field = Math.Clamp(value, 0, 100); } = 80;

    int? menuVolume;

    /// <summary>Volume percentage shared by the menu, song previews and jukebox.</summary>
    public int MenuVolume
    {
        get => menuVolume ?? 32;
        set => menuVolume = Math.Clamp(value, 0, 100);
    }

    public bool Preview { get; set; } = true;
    public bool Normalize { get; set; } = true;
    public bool WriteTags { get; set; }
    public bool MutedVocals { get; set; }

    /// <summary>Applies center cancellation to the backing audio during playback.</summary>
    public bool Suppress { get; set; }

    public LyricPreferences Lyrics { get; set; } = new();
    public RepositorySettings Repositories { get; set; } = new();

    public bool Centered { get; set; }
    public bool Wrap { get; set; } = true;
    public bool Shadow { get; set; } = true;
    public bool Progressive { get; set; } = true;

    /// <summary>Size of both lyric lines as a percentage of the theme's default.</summary>
    public int LyricSize { get; set => field = Math.Clamp(value, 50, 200); } = 100;

    public void ChangeLyricSize(int steps) => LyricSize += 10 * steps;

    public LyricJumpMode LyricJump
    {
        get;
        set => field = Enum.IsDefined(value) ? value : LyricJumpMode.GapsOnly;
    } = LyricJumpMode.GapsOnly;

    /// <summary>Maximum lift in physical pixels, independent of lyric size.</summary>
    public int LyricJumpHeight { get; set => field = Math.Clamp(value, 1, 100); } = 5;

    public bool Autoplay { get; set; }
    public bool Fullscreen { get; set; }
    public int Monitor { get; set; }

    /// <summary>Delay in milliseconds applied to the entire stage relative to the output device.</summary>
    public int VideoDelayMs { get; set; }
    public bool Video { get; set; } = true;

    /// <summary>Saved numeric value of the video fill mode, retained across theme changes.</summary>
    public int Bars { get; set; } = (int)VideoBars.Blurred;

    public bool Roformer { get; set; }

    /// <summary>
    /// Per-run requirement for an accelerated separation backend. Excluded from the profile.
    /// </summary>
    [JsonIgnore] public bool RequireGpu { get; set; }

    // Only the desktop retries on the next port when the default is busy.
    public const int DefaultPort = 8000;

    public int Port { get; set; } = DefaultPort;

    /// <summary>Whether the guest service listens beyond the local machine.</summary>
    public bool Lan { get; set; }

    /// <summary>Optional public URL advertised to guests when using a reverse proxy.</summary>
    public string Url { get; set; } = "";

    /// <summary>Seconds of inactivity before an eligible playlist or vocal selection starts.</summary>
    public int Timeout { get; set; } = 15;

    /// <summary>Minutes of upcoming requests whose order the scheduler promises to keep.</summary>
    public int Horizon { get; set; } = 8;

    sealed class SongData
    {
        public Dictionary<string, int> Gaps { get; set; } = [];
        public Dictionary<string, int> Plays { get; set; } = [];
        public HashSet<string> Broken { get; set; } = [];
        public HashSet<string> Favorites { get; set; } = [];
    }

    SongData songs = new();
    bool songsDirty = true;

    /// <summary>Per-chart lyric timing adjustments in milliseconds, keyed by chart path.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public Dictionary<string, int> Gaps { get => songs.Gaps; init => songs.Gaps = value; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public Dictionary<string, int> Plays { get => songs.Plays; init => songs.Plays = value; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public HashSet<string> Broken { get => songs.Broken; init => songs.Broken = value; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public HashSet<string> Favorites { get => songs.Favorites; init => songs.Favorites = value; }

    /// <summary>Older profiles stored both sets of fields in settings.json.</summary>
    public static Settings Load()
    {
        var settings = Storage.Load<Settings>("settings.json");

        // A previous migration may have stopped between the two file replacements.
        if (File.Exists(Path.Combine(Storage.Home, "songs.json")))
        {
            settings.songs = Storage.Load<SongData>("songs.json");
            settings.songsDirty = false;
        }

        return settings;
    }

    /// <summary>Translate older profile settings into their individual controls after loading.</summary>
    void IJsonOnDeserialized.OnDeserialized()
    {
        // Before separate volume controls, previews played at 40% of music volume.
        menuVolume ??= (int)Math.Round(Volume * .4);

        if (Lyrics.LegacyReducedMotion)
        {
            LyricJump = LyricJumpMode.Off;
            Lyrics.Zoom = 100;
            Lyrics.Transition = LineTransition.Instant;
            Lyrics.Highlighting = HighlightTransition.Instant;
            Lyrics.Golden = GoldenEffect.Off;
            Lyrics.ChartHighlight = false;
            Lyrics.ChartAnimations = false;
        }
    }

    /// <summary>Adjusts one volume control and returns the resulting level for the notification.</summary>
    /// <param name="music">True for singing volume, false for the menu, previews and jukebox.</param>
    /// <param name="steps">Signed number of volume increments.</param>
    public int ChangeVolume(bool music, int steps)
    {
        if (music)
            Volume += 5 * steps;
        else
            MenuVolume += 5 * steps;

        return music ? Volume : MenuVolume;
    }

    /// <summary>Updates autoplay eligibility without removing the song from manual searches.</summary>
    public void MarkBroken(Song song, bool broken)
    {
        if (broken)
            Broken.Add(song.File);
        else
            Broken.Remove(song.File);

        SaveSongs();
    }

    /// <summary>Defer the write until the next save so playback can start immediately.</summary>
    public void RecordPlay(Song song)
    {
        Plays[song.File] = Plays.GetValueOrDefault(song.File) + 1;
        songsDirty = true;
    }

    public void SaveSongs()
    {
        Storage.Save("songs.json", songs);
        songsDirty = false;
    }

    public void Save()
    {
        // Commit the migrated data before replacing the only copy in legacy settings.
        if (songsDirty)
            SaveSongs();

        Storage.Save("settings.json", this);
    }
}
