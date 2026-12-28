namespace Karaokous.Tests;

/// <summary>Exercises absolute tempo changes, relative ticks, duets and backward seeks.</summary>
public sealed class TempoTests
{
    [Fact]
    public void HeldNoteSpansTwoTempoChanges()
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

        Assert.True(notes[0].Start == .25 && notes[0].End == .5, "earlier notes ignore later tempo changes");
        Assert.True(notes[1].Start == .5 && notes[1].End == 2.875, "held syllable spans two tempo changes");
        Assert.True(notes[2].Start == 3 && notes[2].End == 3.25, "tempo changes accumulate elapsed seconds once");
    }

    [Fact]
    public void InlineChangesBelongToOneSinger()
    {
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

        Assert.True(duet[0].Lines[0].Start == 1.5 && duet[0].Lines[0].End == 3 && duet[1].Lines[0].Start == 1,
            "an inline change can split a note and each singer restarts at the header tempo");
    }

    [Fact]
    public void BothSingersInheritChangesBeforeFirstMarker()
    {
        var shared = UltraStar.Read("""
            #BPM:120
            B 4 60
            P1
            : 8 4 3 First
            P2
            : 8 4 4 Second
            E
            """, new()).Parts;

        Assert.True(shared.All(part => part.Lines[0].Start == 1.5), "both singers see changes before the first P marker");
    }

    [Fact]
    public void RelativeNotesUseAbsoluteTempoTicks()
    {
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

        Assert.True(relative[1].Start == 2 && relative[1].End == 2.5, "relative notes use absolute BPM ticks");
    }

    [Fact]
    public void SeekingBackwardsDoesNotChangeTheMap()
    {
        var map = new TempoMap(120, .25, ["B 4 60", "B 12 240"]);
        Assert.True(map.Time(16) == 3 && map.Time(2) == .5 && map.Time(4) == .75,
            "looking up a tempo after a backward seek is independent of play order");
    }
}
