using System.Text;
using Melanchall.DryWetMidi.Common;
using Melanchall.DryWetMidi.Core;

// SDL and the application's profile paths are process-wide.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Karaokous.Tests;

/// <summary>Gives one test its own settings, cache and directory of disposable charts.</summary>
internal sealed class TestProfile : IDisposable
{
    readonly string oldHome = Storage.Home;
    readonly string oldProfile = Storage.UserProfile;

    public DirectoryInfo Temp { get; } = Directory.CreateTempSubdirectory("karaokous-");
    public string Songs { get; }
    public string Main => Path.Combine(Songs, "sample.txt");
    public string Audio => Path.Combine(Songs, "back.ogg");

    public TestProfile()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Storage.Home = Temp.CreateSubdirectory("profile").FullName;
        Songs = Temp.CreateSubdirectory("songs").FullName;
    }

    /// <summary>Creates a chart with a case mismatch, a gap and an inline tempo change.</summary>
    public (Song Song, Chart Chart) CreateSong(bool withAudio = false)
    {
        if (withAudio)
        {
            using var noise = MediaTools.Ffmpeg("-f", "lavfi", "-i", "anoisesrc=d=3:c=pink:a=0.1",
                "-ac", "2", "-c:a", "libopus", Audio);

            noise.WaitForExit();
            Assert.Equal(0, noise.ExitCode);
        }
        else
        {
            File.WriteAllBytes(Audio, []);
        }

        File.WriteAllText(Main, """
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

        return Charts.Read(Main);
    }

    public void AddOtherFormats()
    {
        var root = Songs;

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

        var ini = Path.Combine(root, "song.ini");

        File.WriteAllText(ini, "[song]\nname = Chart\nartist = Artist\npreview_start_time = 1500");

        var midi = new MidiFile(new TrackChunk(), new TrackChunk(new SequenceTrackNameEvent("PART VOCALS"),
            new LyricEvent("Test"), new NoteOnEvent((SevenBitNumber)60, (SevenBitNumber)96),
            new NoteOffEvent((SevenBitNumber)60, (SevenBitNumber)0) { DeltaTime = 96 }));

        midi.Write(Path.Combine(root, "notes.mid"));
    }

    public Catalog ScanLibrary()
    {
        AddOtherFormats();

        var library = new Catalog();
        library.Scan([Songs], token: TestContext.Current.CancellationToken);

        return library;
    }

    public void Dispose()
    {
        Storage.Home = oldHome;
        Storage.UserProfile = oldProfile;
        Temp.Delete(true);
    }
}
