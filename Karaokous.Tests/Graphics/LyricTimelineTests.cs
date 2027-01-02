using static Karaokous.LyricTimeline;

namespace Karaokous.Tests;

/// <summary>Checks how preview rows move and how fixed slots fade between lines.</summary>
public sealed class LyricTimelineTests
{
    static readonly Geometry Panel = new(false, 50, 1, 50, double.PositiveInfinity);

    [Fact]
    public void SlideContinuesFromTheOldPreviewPositionEvenAfterASeek()
    {
        var options = new LyricPreferences { Transition = LineTransition.Slide };
        var timeline = new LyricTimeline(options);
        Cue[] rows = [new(0, 2), new(2, 4)];
        Schedule(rows, options, singlePanel: true);

        var preview = timeline.At(rows, Panel, 1.99)[1];
        Assert.False(preview.Current);
        Assert.Equal(50, preview.Offset);
        var arriving = Assert.Single(timeline.At(rows, Panel, 2).ToArray());
        Assert.True(arriving.Current);
        Assert.Equal(preview.Offset, arriving.Offset);
        Assert.Equal(25, Assert.Single(timeline.At(rows, Panel, 2.25).ToArray()).Offset);
        Assert.Equal(0, Assert.Single(timeline.At(rows, Panel, 2.5).ToArray()).Offset);
        Assert.Empty(timeline.At(rows, Panel, 4).ToArray());
        Assert.Equal(preview, timeline.At(rows, Panel, 1.99)[1]);
    }

    [Fact]
    public void FixedLinesFadeInTurnWhenReusingASlot()
    {
        var options = new LyricPreferences { Transition = LineTransition.Fade, Upcoming = 0 };
        var timeline = new LyricTimeline(options);
        Cue[] rows = [new(0, 2), new(2.4, 4)];
        Schedule(rows, options, singlePanel: true);

        var leaving = Assert.Single(timeline.At(rows, Panel, 2.1).ToArray());
        var entering = Assert.Single(timeline.At(rows, Panel, 2.3).ToArray());
        Assert.Equal(0, leaving.Index);
        Assert.Equal(1, entering.Index);
        Assert.Equal(leaving.Offset, entering.Offset);
        Assert.Equal(.5, leaving.Opacity, 6);
        Assert.Equal(.5, entering.Opacity, 6);
        Assert.Equal(leaving, Assert.Single(timeline.At(rows, Panel, 2.1).ToArray()));
    }
}
