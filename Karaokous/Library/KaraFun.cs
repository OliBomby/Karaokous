using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Karaokous;

/// <summary>Imports unprotected ZIP and KFNB projects. Only recognized media leave the archive.</summary>
internal static class KaraFun
{
    sealed record Entry(string Name, long Length, Action<Stream> Copy);
    const int MaxEntries = 512;
    const int MaxLyrics = 16_000_000;
    const int MaxMedia = 1_000_000_000;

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

        string Extract(Entry item, string stem)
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

        var main = audio.FirstOrDefault(e => !Charts.IsVideo(e.Name)) ?? audio[0];
        var video = entries.FirstOrDefault(e => Charts.IsVideo(e.Name));
        var second = audio.FirstOrDefault(e => e != main && !Charts.IsVideo(e.Name));
        string path = Extract(main, "song");
        var song = new Song(file, tags["ARTIST"], tags["TITLE"], path)
        {
            Id = id,
            Voices = chart.Parts.Length,
            Video = video == null ? null : video == main ? path : Extract(video, "video"),
            Instrumental = second == null ? null : Extract(second, "instrumental")
        };
        return (song, chart);
    }

    internal static Chart ReadLyrics(string text, Dictionary<string, string> tags)
    {
        var lyrics = new TimedLyrics();
        var rows = new SortedDictionary<int, string>();
        var clocks = new SortedDictionary<int, string>();
        int voice = 0;
        void Finish()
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

        foreach (string row in text.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (row.StartsWith('['))
                Finish();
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
        Finish();
        return lyrics.Build();
    }
}
