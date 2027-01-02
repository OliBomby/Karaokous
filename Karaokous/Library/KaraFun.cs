using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Karaokous;

/// <summary>Imports unprotected ZIP and KFNB projects. Only recognized media leave the archive.</summary>
internal static class KaraFun
{
    /// <summary>A project entry that can be copied without extracting the entire archive.</summary>
    /// <param name="Name">Filename within the project.</param>
    /// <param name="Length">Declared size in bytes.</param>
    /// <param name="Copy">Copies the entry into the supplied output stream.</param>
    sealed record Entry(string Name, long Length, Action<Stream> Copy);
    const int MaxEntries = 512;
    const int MaxLyrics = 16_000_000;
    const int MaxMedia = 1_000_000_000;

    /// <summary>Opens a ZIP or unprotected binary KaraFun project.</summary>
    /// <param name="file">Path to the KFN file.</param>
    /// <returns>Catalog entry and matching timed chart.</returns>
    public static (Song, Chart) Read(string file)
    {
        using var stream = File.OpenRead(file);
        using var reader = new BinaryReader(stream);
        string signature = Encoding.ASCII.GetString(reader.ReadBytes(4));
        if (signature == "KFNB")
            return Import(file, DirectoryEntries(reader));

        stream.Position = 0;
        using var zip = new ZipArchive(stream);
        if (zip.Entries.Count > MaxEntries)
            throw new InvalidDataException("Too many KFN entries");
        var entries = zip.Entries.Select(item => new Entry(item.Name, item.Length, output =>
        {
            using var input = item.Open();
            Copy(input, output, item.Length);
        }));
        return Import(file, entries.ToArray());
    }

    /// <summary>Validates the binary directory and records each media offset.</summary>
    /// <param name="input">Reader positioned just after the KFNB signature.</param>
    /// <returns>Entries whose copy actions use the still-open input stream.</returns>
    static Entry[] DirectoryEntries(BinaryReader input)
    {
        var stream = input.BaseStream;
        while (true)
        {
            string key = Encoding.ASCII.GetString(input.ReadBytes(4));
            byte type = input.ReadByte();
            int value = input.ReadInt32();
            if (type == 2 && value >= 0)
                stream.Seek(value, SeekOrigin.Current);
            else if (type != 1)
                throw new InvalidDataException("Invalid KFN field");
            if (key == "ENDH")
                break;
            if (stream.Position > MaxLyrics)
                throw new InvalidDataException("KFN header too large");
        }

        int count = input.ReadInt32();
        if (count is < 1 or > MaxEntries)
            throw new InvalidDataException("Invalid KFN directory");

        var entries = new List<Entry>();
        long origin = 0;
        for (int i = 0; i < count; i++)
        {
            int length = input.ReadInt32();
            if (length is < 1 or > 4096)
                throw new InvalidDataException("Invalid KFN filename");

            string name = Encoding.UTF8.GetString(input.ReadBytes(length));
            input.ReadInt32(); // Media kind
            int size = input.ReadInt32();
            int offset = input.ReadInt32();
            int stored = input.ReadInt32();
            int flags = input.ReadInt32();
            if (flags != 0 || size != stored)
                throw new InvalidDataException("Protected or compressed KFNB entries are unsupported");
            if (offset < 0 || size < 0)
                throw new InvalidDataException("Invalid KFN entry");

            entries.Add(new(name, size, output =>
            {
                stream.Position = origin + offset;
                Copy(stream, output, size);
            }));
        }
        origin = stream.Position;
        return entries.ToArray();
    }

    /// <summary>Copies exactly the declared number of bytes from one archive entry.</summary>
    /// <param name="source">Input positioned at the start of the entry.</param>
    /// <param name="output">Destination left open for the caller.</param>
    /// <param name="remaining">Number of bytes to copy.</param>
    static void Copy(Stream source, Stream output, long remaining)
    {
        var buffer = new byte[65536];
        while (remaining > 0)
        {
            int length = (int)Math.Min(buffer.Length, remaining);
            source.ReadExactly(buffer, 0, length);
            output.Write(buffer, 0, length);
            remaining -= length;
        }
    }

    /// <summary>Publishes a complete media file in the project cache.</summary>
    /// <param name="folder">Project cache directory.</param>
    /// <param name="item">Media entry to copy.</param>
    /// <param name="stem">Chosen basename without extension.</param>
    /// <returns>Path to the cached recording.</returns>
    static string Extract(string folder, Entry item, string stem)
    {
        if (item.Length > MaxMedia)
            throw new InvalidDataException("KFN media too large");

        string target = Path.Combine(folder, stem + Path.GetExtension(item.Name));
        if (File.Exists(target) && new FileInfo(target).Length == item.Length)
            return target;

        string temp = target + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var output = File.Create(temp))
                item.Copy(output);
            File.Move(temp, target, true);
        }
        finally
        {
            File.Delete(temp);
        }
        return target;
    }

    /// <summary>Reads Song.ini and caches the selected recordings.</summary>
    /// <param name="file">Path to the KFN project.</param>
    /// <param name="entries">Validated project directory.</param>
    /// <returns>Catalog entry with local media paths and its parsed chart.</returns>
    static (Song, Chart) Import(string file, Entry[] entries)
    {
        var ini = entries.FirstOrDefault(e => e.Name.Equals("song.ini", StringComparison.OrdinalIgnoreCase));
        if (ini == null || ini.Length > MaxLyrics)
            throw new InvalidDataException("Missing or oversized KFN Song.ini");

        using var contents = new MemoryStream();
        ini.Copy(contents);
        contents.Position = 0;
        using var reader = new StreamReader(contents, Encoding.UTF8);
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        TimedLyrics.DefaultTags(file, tags);
        var chart = ReadLyrics(reader.ReadToEnd(), tags);
        if (chart.Parts.Length == 0)
            throw new InvalidDataException("Missing synchronized KFN lyrics");

        var audio = entries.Where(e => Charts.IsRecording(e.Name)).ToArray();
        if (audio.Length == 0)
            throw new InvalidDataException("Missing KFN recording");

        long id = Charts.ChartId(file);
        string folder = Path.Combine(Storage.Home, "kfn", id.ToString(), File.GetLastWriteTimeUtc(file).Ticks.ToString());
        Directory.CreateDirectory(folder);

        var main = audio.FirstOrDefault(e => !Charts.IsVideo(e.Name)) ?? audio[0];
        var video = entries.FirstOrDefault(e => Charts.IsVideo(e.Name));
        var second = audio.FirstOrDefault(e => e != main && !Charts.IsVideo(e.Name));
        string path = Extract(folder, main, "song");
        var song = new Song(file, tags["ARTIST"], tags["TITLE"], path)
        {
            Id = id,
            Voices = chart.Parts.Length,
            Video = video == null ? null : video == main ? path : Extract(folder, video, "video"),
            Instrumental = second == null ? null : Extract(folder, second, "instrumental")
        };
        return (song, chart);
    }

    /// <summary>Pairs one section's numbered lyric rows with its centisecond timestamps.</summary>
    /// <param name="lyrics">Destination for the parsed vocal lines.</param>
    /// <param name="rows">Text rows cleared after use.</param>
    /// <param name="clocks">Timing rows cleared after use.</param>
    /// <param name="voice">Number of voices already added, advanced for a complete section.</param>
    static void FinishVoice(TimedLyrics lyrics, SortedDictionary<int, string> rows,
        SortedDictionary<int, string> clocks, ref int voice)
    {
        if (rows.Count > 0 && clocks.Count > 0)
        {
            voice++;
            var times = clocks.Values.SelectMany(c => c.Split(',', StringSplitOptions.RemoveEmptyEntries))
                .Select(n => Charts.Number(n) / 100).ToArray();
            int index = 0;
            foreach (string row in rows.Values)
            {
                var notes = new List<Syllable>();
                foreach (Match piece in Regex.Matches(row, @"[^ /]+ *"))
                {
                    if (index >= times.Length)
                        break;
                    double start = times[index++];
                    double end = index < times.Length ? times[index] : start + 1;
                    notes.Add(new(start, end, piece.Value.Replace('_', ' ')));
                }
                lyrics.Add($"P{voice}", new(notes.ToArray()));
            }
        }
        clocks.Clear();
        rows.Clear();
    }

    /// <summary>Reads numbered text and synchronization fields from Song.ini.</summary>
    /// <param name="text">Song.ini contents.</param>
    /// <param name="tags">Metadata dictionary updated with fields present in the chart.</param>
    /// <returns>One part per section that contains both text and timing.</returns>
    internal static Chart ReadLyrics(string text, Dictionary<string, string> tags)
    {
        var lyrics = new TimedLyrics();
        var rows = new SortedDictionary<int, string>();
        var clocks = new SortedDictionary<int, string>();
        int voice = 0;
        foreach (string row in text.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (row.StartsWith('['))
                FinishVoice(lyrics, rows, clocks, ref voice);
            var fields = row.Split('=', 2);
            if (fields.Length < 2)
                continue;
            string key = fields[0].ToLowerInvariant();
            if (key is "artist" or "title")
                tags[key] = fields[1];
            if (key.Length > 4 && int.TryParse(key[4..], out int i))
            {
                if (key.StartsWith("text"))
                    rows[i] = fields[1];
                else if (key.StartsWith("sync"))
                    clocks[i] = fields[1];
            }
        }
        FinishVoice(lyrics, rows, clocks, ref voice);
        return lyrics.Build();
    }
}
