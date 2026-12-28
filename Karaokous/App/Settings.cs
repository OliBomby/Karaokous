using System.Text.Json.Serialization;

namespace Karaokous;

// These numbers are part of settings.json. Keep existing values stable.
internal enum VideoBars { Black = 0, Background = 1, Darkened = 2, Blurred = 3 }

internal sealed class Settings : IJsonOnDeserialized
{
    public string Theme { get; set; } = "default";
    public string[] Folders { get; set; } = [Path.Combine(Storage.UserProfile, "Songs")];
    public bool ShowHiddenFolders { get; set; }

    public string Output { get; set; } = "";
    public int Volume { get; set => field = Math.Clamp(value, 0, 100); } = 80;
    int? menuVolume;
    public int MenuVolume
    {
        get => menuVolume ?? 32;
        set => menuVolume = Math.Clamp(value, 0, 100);
    }

    public bool Preview { get; set; } = true;
    public bool Normalize { get; set; } = true;
    public bool WriteTags { get; set; }
    public bool MutedVocals { get; set; }
    public bool Suppress { get; set; }

    public bool Centered { get; set; }
    public bool Wrap { get; set; } = true;
    public bool Shadow { get; set; } = true;
    public bool Progressive { get; set; } = true;

    public bool Autoplay { get; set; }
    public bool Fullscreen { get; set; }
    public int Monitor { get; set; }
    public int VideoDelayMs { get; set; }
    public bool Video { get; set; } = true;
    public int Bars { get; set; } = (int)VideoBars.Blurred;

    public bool Roformer { get; set; }
    [JsonIgnore] public bool RequireGpu { get; set; }

    // Only the desktop retries on the next port when the default is busy.
    public const int DefaultPort = 8000;
    public int Port { get; set; } = DefaultPort;
    public bool Lan { get; set; }
    public string Url { get; set; } = "";

    // The idle timeout is in seconds. The confirmation horizon is in minutes.
    public int Timeout { get; set; } = 15;
    public int Horizon { get; set; } = 8;

    public Dictionary<string, int> Gaps { get; set; } = [];
    public Dictionary<string, int> Plays { get; set; } = [];
    public HashSet<string> Broken { get; set; } = [];
    public HashSet<string> Favorites { get; set; } = [];

    // Profiles created before the two volume controls played previews
    // at 40% of music volume. Preserve that level once, including mute.
    void IJsonOnDeserialized.OnDeserialized() =>
        menuVolume ??= (int)Math.Round(Volume * .4);

    public int ChangeVolume(bool music, int steps)
    {
        if (music) Volume += 5 * steps;
        else MenuVolume += 5 * steps;
        return music ? Volume : MenuVolume;
    }

    public void MarkBroken(Song song, bool broken)
    {
        if (broken) Broken.Add(song.File);
        else Broken.Remove(song.File);
        Save();
    }

    public void Save() => Storage.Save("settings.json", this);
}
