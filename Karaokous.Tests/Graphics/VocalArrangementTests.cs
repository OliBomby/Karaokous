namespace Karaokous.Tests;

/// <summary>Checks which singers share a panel and how each displayed line identifies its singers.</summary>
public sealed class VocalArrangementTests
{
    static readonly Part[] Singers = [
        new("One", [new([new(0, 1, "First")])]) { Color = "#FF5566" },
        new("Two", [new([new(1, 2, "Second")])]) { Color = "#FF5566" },
        new("Three", [new([new(1.4, 3, "Third")])])
    ];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CombinedColorsAreVisibleBeforeTheCueAndSeparateColorsOnlyDuringIt(bool combined)
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var p = settings.Lyrics;
        p.SingerColors = SingerStyleMode.ChartAndGenerated;
        p.Layout = combined ? SingerLayout.Combined : SingerLayout.Separate;
        p.Current = "#FFFFFF";
        p.Highlight = "#FFFF00";
        using var canvas = new Canvas(settings);
        var styles = new LyricStyles(canvas.Text, p);
        var arrangement = new VocalArrangement(Singers, p, styles);
        Assert.Equal(combined, arrangement.Combined);
        Assert.Equal(combined ? 2 : 3, arrangement.Passages[0].Panels.Length);
        Assert.Equal(combined ? 2 : 1, arrangement.Passages[0].Panels[0].Lines.Length);
        var colors = Singers.Select(s => arrangement.Accent(s.Lines[0])!.Value).ToArray();
        Assert.Equal(LyricStyles.Parse("#FF5566"), colors[0]);
        Assert.Equal(3, colors.Distinct().Count());
        var layout = new LyricLayout(canvas.Text, arrangement.Passages[0].Panels, settings, arrangement);
        var row = layout.Panels(768)[0].Rows[0];
        var ink = row.Current.Inks[0];
        Assert.Equal(combined ? colors[0] : LyricStyles.Parse(p.Current), ink.Normal.Fill);
        Assert.Equal(combined ? System.Drawing.Color.White : colors[0], ink.Active.Fill);
        Assert.NotEqual(ink.Normal.Fill, row.Preview.Inks[0].Normal.Fill);
    }

    [Fact]
    public void ChartColorsLeaveUnassignedSingersOnTheUsualHighlightInSeparatePanels()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var options = settings.Lyrics;
        options.SingerColors = SingerStyleMode.Chart;
        options.Layout = SingerLayout.Separate;
        options.Highlight = "#FFCC00";
        using var canvas = new Canvas(settings);
        var styles = new LyricStyles(canvas.Text, options);
        var palette = styles.Palette(Singers);
        Assert.Single(palette);
        Assert.Equal(LyricStyles.Parse("#FF5566"), palette[Singers[0]]);
        var arrangement = new VocalArrangement(Singers, options, styles);
        var layout = new LyricLayout(canvas.Text, Singers, settings, arrangement);
        var panels = layout.Panels(768);
        foreach (int i in new[] { 1, 2 })
        {
            Assert.Null(arrangement.Accent(Singers[i].Lines[0]));
            Assert.Equal(LyricStyles.Parse(options.Highlight), panels[i].Rows[0].Current.Inks[0].Active.Fill);
        }
    }

    [Fact]
    public void ChartColorsOnlyGenerateMissingColorsWhenTheLayoutActuallyCombinesSingers()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var options = settings.Lyrics;
        options.SingerColors = SingerStyleMode.Chart;
        using var canvas = new Canvas(settings);
        var styles = new LyricStyles(canvas.Text, options);
        var uncolored = Singers.Select(s => s with { Color = null }).ToArray();

        Assert.Empty(styles.Palette(uncolored[..2]));
        var trio = new VocalArrangement(uncolored, options, styles);
        Assert.True(trio.Combined);
        var colors = styles.Palette(uncolored);
        Assert.Equal(3, colors.Values.Distinct().Count());
        foreach (var singer in uncolored)
            Assert.Equal(colors[singer], trio.Accent(singer.Lines[0]));

        options.Layout = SingerLayout.Separate;
        Assert.Empty(styles.Palette(uncolored));
        options.Layout = SingerLayout.Combined;
        var duet = styles.Palette(Singers[..2]);
        Assert.Equal(LyricStyles.Parse("#FF5566"), duet[Singers[0]]);
        Assert.NotEqual(duet[Singers[0]], duet[Singers[1]]);
    }

    [Fact]
    public void AutomaticCombinesLargerCastsWithColorsAndKeepsOneCentralGroupLine()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        using var canvas = new Canvas(settings);
        var p = settings.Lyrics;
        var styles = new LyricStyles(canvas.Text, p);
        var group = new Phrase([new(4, 6, "All")]) { Shared = true };
        var parts = Singers.Select(s => s with { Lines = [.. s.Lines, group] }).ToArray();
        VocalArrangement Arrange(Part[] voices) => new(voices, p, styles);
        p.SingerColors = SingerStyleMode.Off;
        Assert.False(Arrange(parts).Combined);
        p.SingerColors = SingerStyleMode.ChartAndGenerated;
        Assert.False(Arrange(parts[..2]).Combined);
        var arrangement = Arrange(parts);
        Assert.True(arrangement.Combined);
        var timeline = arrangement.Passages[0].Panels[0];
        var shared = Assert.Single(timeline.Lines, l => l.Shared);
        Assert.Null(arrangement.Accent(shared));
        p.Highlight = "#FFFF00";
        var layout = new LyricLayout(canvas.Text, arrangement.Passages[0].Panels, settings, arrangement);
        var row = layout.Panels(768)[0].Rows[^1];
        Assert.Equal(LyricStyles.Parse(p.Highlight), row.Current.Inks[0].Active.Fill);
    }

    [Theory]
    [InlineData((int)SingerLayout.Combined)]
    [InlineData((int)SingerLayout.Automatic)]
    public void LyricPositionFollowsSingleCellPassagesBeforeAndAfterAnOverlap(int layout)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Centered = false, Shadow = false, LyricJump = LyricJumpMode.Off };
        settings.Lyrics.Layout = (SingerLayout)layout;
        settings.Lyrics.Upcoming = 0;
        settings.Lyrics.Transition = LineTransition.Instant;
        var together = new Phrase([new(16, 18, "Together")]) { Shared = true };
        Part[] parts = [
            new("First", [new([new(0, 2, "First")]), new([new(7, 12, "Hold")]), together]),
            new("Second", [new([new(2, 4, "Second")]), new([new(8, 10, "Echo")]), together]),
            new("Third", [together])
        ];
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        using var lyrics = new Lyrics(canvas, parts, settings);

        int Top(double time)
        {
            surface.Begin(SkiaSharp.SKColors.Black);
            lyrics.Draw(time);
            canvas.End();
            int first = Array.FindIndex(surface.Bitmap.Pixels, pixel => pixel.Red > 0);
            Assert.True(first >= 0);
            return first / surface.Bitmap.Width;
        }

        int bottom = surface.Bitmap.Height * 3 / 4;
        Assert.True(Top(1) > bottom);
        Assert.True(Top(3) > bottom);
        int duet = Top(9);
        Assert.True(duet < bottom);
        Assert.True(Top(17) > bottom);

        // Ctrl+K changes the live setting without rebuilding the arrangement.
        settings.Centered = true;
        Assert.True(Top(17) < bottom);
        Assert.Equal(duet, Top(9));
        Assert.True(Top(1) < bottom);
    }

    [Fact]
    public void CombinedKeepsTheHeldLineInPlaceAsAnEchoAppearsAndOnSeek()
    {
        using var profile = new TestProfile();
        var settings = new Settings { Shadow = false, LyricJump = LyricJumpMode.Off };
        settings.Lyrics.Layout = SingerLayout.Combined;
        settings.Lyrics.Upcoming = 0;
        settings.Lyrics.Zoom = 100;
        settings.Lyrics.Transition = LineTransition.Instant;
        settings.Lyrics.Highlight = "#FFFF00";
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        Part[] parts = [
            new("First", [new([new(0, 7, "Hold")])]),
            new("Second", [new([new(2, 4, "Echo")])]),
            new("Backing", [new([new(12, 14, "Later")])]) { Backing = true }
        ];
        using var lyrics = new Lyrics(canvas, parts, settings);
        int[] WhitePixels(double time)
        {
            surface.Begin(SkiaSharp.SKColors.Black);
            lyrics.Draw(time);
            canvas.End();
            return surface.Bitmap.Pixels.Select((c, i) => (c, i))
                .Where(p => p.c.Red > 220 && p.c.Green > 220 && p.c.Blue > 220).Select(p => p.i).ToArray();
        }

        var solo = WhitePixels(1);
        Assert.NotEmpty(solo);
        Assert.InRange(solo.Min() / Canvas.Width, 300, 385);
        var both = WhitePixels(3);
        Assert.Equal(solo, both.Where(p => p / Canvas.Width < 480));
        Assert.Contains(both, p => p / Canvas.Width > 510);
        Assert.Equal(solo, WhitePixels(5));
        Assert.Equal(both, WhitePixels(3));
    }

    [Fact]
    public void CombinedDrawsAnExplicitlyLabeledSubgroupOnceAndKeepsBothParts()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var p = settings.Lyrics;
        p.Layout = SingerLayout.Combined;
        p.SingerColors = p.SingerSymbols = SingerStyleMode.Chart;
        using var canvas = new Canvas(settings);
        var styles = new LyricStyles(canvas.Text, p);
        var group = new Phrase([new(0, 1, "Duet")])
        { Shared = true, SingerSymbols = "▲ ■", GroupColor = "#E5D9FF" };
        Part[] parts = [new("A", [group]), new("B", [group with { }]), Singers[2]];
        var combined = new VocalArrangement(parts, p, styles);
        var duet = Assert.Single(combined.Passages.SelectMany(g => g.Panels)
            .SelectMany(panel => panel.Lines), l => l.Shared);
        Assert.Equal("▲ ■", combined.Symbols(duet));
        Assert.Equal(LyricStyles.Parse(group.GroupColor), combined.Accent(duet));

        p.Layout = SingerLayout.Separate;
        var panels = new VocalArrangement(parts, p, styles).Passages[0].Panels;
        Assert.All(panels[..2], panel => Assert.True(Assert.Single(panel.Lines).Shared));
    }

    [Fact]
    public void SharedResponsesStayInEachPanelAndAppearOnceInCombinedLayout()
    {
        using var profile = new TestProfile();
        var chart = Ass.Read("""
            [Events]
            Comment: 0,0:00:00.00,0:00:01.00,Sample KM [Up] - One,,0,0,0,karaoke,First
            Comment: 0,0:00:01.00,0:00:02.00,Sample KM [Up] - Two,,0,0,0,karaoke,Second
            Comment: 0,0:00:04.00,0:00:10.00,Sample KM [Up],,0,0,0,karaoke,Together
            Comment: 0,0:00:05.00,0:00:06.00,Sample KM [Down],,0,0,0,karaoke,Echo
            Comment: 0,0:00:07.00,0:00:08.00,Sample KM [Down],,0,0,0,karaoke,Again
            """, new());
        Assert.Equal(["One", "Two"], chart.Parts.Select(p => p.Name));
        Assert.All(chart.Parts, p => Assert.Equal([4, 5, 7], p.Lines.Where(l => l.Shared).Select(l => l.Start)));

        var settings = new Settings();
        using var canvas = new Canvas(settings);
        var options = settings.Lyrics;
        var styles = new LyricStyles(canvas.Text, options);
        var separate = new VocalArrangement(chart.Parts, options, styles);
        var panels = Assert.Single(separate.Passages).Panels;
        Assert.Equal(2, panels.Length);
        Assert.All(panels, panel => Assert.Equal([4, 5, 7], panel.Lines.Where(l => l.Shared).Select(l => l.Start)));

        options.Layout = SingerLayout.Combined;
        var combined = new VocalArrangement(chart.Parts, options, styles);
        var passage = combined.Passages[^1];
        var panel = Assert.Single(passage.Panels);
        Assert.Equal(3, panel.Lines.Length);
        Assert.All(panel.Lines, line => Assert.True(line.Shared));
        var layout = new LyricLayout(canvas.Text, passage.Panels, settings, combined);
        var rows = layout.Panels(768)[0].Rows;
        Assert.Equal([4, 5, 7], rows.Select(r => r.Start));
        Assert.Equal([10, 6, 8], rows.Select(r => r.End));
    }

    [Theory]
    [InlineData((int)LineTransition.Slide)]
    [InlineData((int)LineTransition.Fade)]
    [InlineData((int)LineTransition.Instant)]
    public void SimultaneousLinesHighlightIndependentlyAndKeepTheirPositionsOnSeek(int transition)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Shadow = false, LyricJump = LyricJumpMode.Off };
        var options = settings.Lyrics;
        options.Transition = (LineTransition)transition;
        options.Upcoming = 0;
        options.Zoom = 100;
        options.Highlight = "#FF0000";
        Part part = new("One", [
            new([new(1, 7, "Hold")]),
            new([new(2, 4, "Echo")]),
            new([new(2, 3, "Answer")]),
            new([new(6, 9, "Last")])
        ]);
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(683, 384);
        using var lyrics = new Lyrics(canvas, [part], settings);

        int[] Highlights(double time)
        {
            surface.Begin(SkiaSharp.SKColors.Black);
            lyrics.Draw(time);
            canvas.End();
            return surface.Bitmap.Pixels.Select((c, i) => (c, i))
                .Where(p => p.c.Red > 220 && p.c.Green < 30).Select(p => p.i).ToArray();
        }

        var lead = Highlights(1.5);
        Assert.NotEmpty(lead);
        var all = Highlights(2.5);
        var two = Highlights(3.6);
        Assert.True(all.Length > two.Length && two.Length > lead.Length);
        Assert.Equal(lead, all.Take(lead.Length));
        Assert.Equal(lead, Highlights(5));
        var last = Highlights(8);
        Assert.NotEmpty(last);
        if (options.Transition != LineTransition.Slide)
            Assert.True(last.Min() > lead.Max());
        Assert.Equal(all, Highlights(2.5));
    }

    [Theory]
    [InlineData((int)LineTransition.Slide)]
    [InlineData((int)LineTransition.Fade)]
    [InlineData((int)LineTransition.Instant)]
    public void FastResponsesPreviewInSingingOrderWhileTheFirstLineIsHeld(int transition)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Centered = true, Shadow = false, LyricJump = LyricJumpMode.Off };
        var options = settings.Lyrics;
        options.Transition = (LineTransition)transition;
        options.Upcoming = 1;
        options.Zoom = 100;
        options.Highlight = "#FF0000";
        options.Current = "#00FF00";
        Part part = new("One", [
            new([new(1, 7, "Hold")]),
            new([new(2, 2.25, "Quick")]),
            new([new(2.25, 2.6, "Answer")]),
            new([new(2.6, 3, "Again")]),
            new([new(8, 10, "Next")])
        ]);
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(683, 384);
        using var lyrics = new Lyrics(canvas, [part], settings);

        // Read the three consecutive rows in the singer's panel. Red is
        // being sung, green is a preview and a dash is an empty position.
        string Rows(double time)
        {
            surface.Begin(SkiaSharp.SKColors.Black);
            lyrics.Draw(time);
            canvas.End();
            var pixels = surface.Bitmap.Pixels;
            int width = surface.Bitmap.Width;
            char[] rows = ['-', '-', '-'];
            for (int i = 0; i < rows.Length; i++)
            {
                int y = surface.Bitmap.Height / 2 + (int)(i * LyricLayout.RowSpacing * canvas.Scale);
                var band = pixels.AsSpan((y - 10) * width, 20 * width);
                foreach (var color in band)
                    if (color.Red > 160 || color.Green > 160)
                    {
                        rows[i] = color.Red > color.Green ? 'R' : 'G';
                        break;
                    }
            }
            return new string(rows);
        }

        Assert.Equal("RGG", Rows(1.8));
        Assert.Equal("RRG", Rows(2.1));
        Assert.Equal(options.Transition == LineTransition.Slide ? "RRG" : "RGR", Rows(2.59));
        Assert.Equal("R--", Rows(3.75));
        Assert.Equal("RGG", Rows(1.8));
    }

    [Fact]
    public void FixedPreviewsReturnToTheNormalRotationAfterAnOverlapAndRest()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        settings.Lyrics.Transition = LineTransition.Fade;
        settings.Lyrics.Upcoming = 2;
        settings.Lyrics.PreviewSeconds = 4;
        Part part = new("One", [
            new([new(1, 7, "Hold")]),
            new([new(2, 3, "Quick")]),
            new([new(3, 4, "Answer")]),
            new([new(4, 5, "Again")]),
            new([new(15, 16, "Next")]),
            new([new(16, 17, "Verse")])
        ]);
        using var canvas = new Canvas(settings);
        var layout = new LyricLayout(canvas.Text, [part], settings);
        var rows = layout.Panels(768)[0].Rows;

        Assert.Equal([0, 1, 2, 3, 0, 1], rows.Select(row => row.Slot));
        Assert.Equal([1, 2, 3, 4], rows.Where(r => r.VisibleFrom(4) <= 1).Select(r => r.Start));
    }

    [Fact]
    public void CombinedTrimsBriefHoldsAcrossSingersWithoutEditingTheChart()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        settings.Lyrics.Layout = SingerLayout.Combined;
        using var canvas = new Canvas(settings);
        var parts = new Part[] {
            new("First", [new([new(0, 2.04, "First")])]),
            new("Next", [new([new(2, 4, "Next")])])
        };
        var arrangement = new VocalArrangement(parts, settings.Lyrics, new LyricStyles(canvas.Text, settings.Lyrics));
        var lines = Assert.Single(arrangement.Passages[0].Panels).Lines;
        Assert.Equal(2, lines[0].End);
        Assert.Equal(2.04, parts[0].Lines[0].End);
        Assert.NotNull(arrangement.Accent(lines[0]));
        Assert.NotEqual(arrangement.Accent(lines[0]), arrangement.Accent(lines[1]));
    }

    [Fact]
    public void CombinedKeepsAlternatingSingersInTheirCellsAndReturnsToCenterForSequentialLines()
    {
        static Phrase Line(double start, double end) => new([new(start, end, "Line")]);
        Part first = new("One", [Line(0, 3), Line(5, 7), Line(9, 11), Line(15, 17)]);
        Part second = new("Two", [Line(3, 5), Line(6.8, 8), Line(8.1, 9.2), Line(11, 15)]);
        var cues = new[] { first, second }.SelectMany(p => p.Lines.Select(l => new CombinedGrid.Cue(p, l)));
        var passage = Assert.Single(CombinedGrid.Plan(CombinedGrid.Timeline(cues)));

        Assert.Equal(2, passage.Panels.Length);
        // The second singer was already in the middle when the first duet started.
        Assert.Equal([0, 3, 6.8, 8.1, 11, 15], passage.Panels[0].Lines.Select(l => l.Start));
        Assert.Equal([5, 9], passage.Panels[1].Lines.Select(l => l.Start));
    }

    [Fact]
    public void CombinedGivesNestedRepliesAndBackingTheirOwnCellsUntilEveryoneRests()
    {
        Part lead = new("Lead", []);
        Part reply = new("Reply", []);
        Part backing = new("Backing", []) { Backing = true };
        var timeline = CombinedGrid.Timeline([
            new(lead, new([new(0, 2, "Intro")])),
            new(lead, new([new(4, 12, "Hold")])),
            new(reply, new([new(5, 6, "Reply")])),
            new(backing, new([new(5.5, 7, "Backing")])),
            new(reply, new([new(6.1, 6.8, "Answer")])),
            new(reply, new([new(14, 16, "Solo")]))
        ]);

        var passages = CombinedGrid.Plan(timeline);
        Assert.Equal([1, 3, 1], passages.Select(p => p.Panels.Length));
        Assert.Equal(2, passages[1].From);
        Assert.Equal(12, passages[2].From);
        var cells = passages[1].Panels;
        Assert.Equal([4], cells[0].Lines.Select(l => l.Start));
        Assert.Equal([5, 6.1], cells[1].Lines.Select(l => l.Start));
        Assert.Equal([5.5], cells[2].Lines.Select(l => l.Start));
    }

    [Fact]
    public void CombinedRemembersSingersAfterOtherVoicesBorrowTheirCellsAndAfterRests()
    {
        Part first = new("One", []);
        Part second = new("Two", []);
        Part third = new("Three", []);
        Part fourth = new("Four", []);
        var timeline = CombinedGrid.Timeline([
            new(first, new([new(0, 3, "One")])),
            new(second, new([new(1, 2, "Two")])),
            new(third, new([new(2, 4, "Three")])),
            new(fourth, new([new(3, 5, "Four")])),
            new(second, new([new(5, 7, "Return")])),
            new(first, new([new(6, 8, "Answer")])),
            new(second, new([new(11, 13, "Again")])),
            new(first, new([new(12, 14, "Answer")]))
        ]);

        var passages = CombinedGrid.Plan(timeline);
        Assert.Equal(2, passages.Length);
        Assert.Equal([0, 3, 6], passages[0].Panels[0].Lines.Select(l => l.Start));
        Assert.Equal([1, 2, 5], passages[0].Panels[1].Lines.Select(l => l.Start));
        Assert.Equal(12, Assert.Single(passages[1].Panels[0].Lines).Start);
        Assert.Equal(11, Assert.Single(passages[1].Panels[1].Lines).Start);
    }

    [Fact]
    public void CombinedAddsAnOuterCellWhenOnlyTheReservedCenterIsFree()
    {
        var timeline = CombinedGrid.Timeline([
            new(new Part("First", []), new([new(0, 2, "Intro")])),
            new(new Part("Second", []), new([new(1, 3, "Reply")])),
            new(new Part("Third", []), new([new(2, 5, "Hold")])),
            new(null, new([new(4, 6, "Everyone")]))
        ]);

        var cells = Assert.Single(CombinedGrid.Plan(timeline)).Panels;
        // Only two voices overlap, but the hold needs a third cell so the
        // chorus can enter in the center without moving either singer.
        Assert.Equal(3, cells.Length);
        Assert.Equal([0, 4], cells[0].Lines.Select(l => l.Start));
        Assert.Equal(1, Assert.Single(cells[1].Lines).Start);
        Assert.Equal(2, Assert.Single(cells[2].Lines).Start);
    }

    [Fact]
    public void CombinedReservesTheCenterBeforeEveryonesEntranceEvenDuringAHold()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        settings.Lyrics.Layout = SingerLayout.Combined;
        using var canvas = new Canvas(settings);
        var group = new Phrase([new(8, 10, "All")]) { Shared = true };
        var hold = new Phrase([new(4, 9, "Hold")]);
        Part[] parts = [
            new("One", [new([new(0, 3, "First")]), hold, group]),
            new("Two", [new([new(1, 2, "Reply")]), new([new(5, 6, "Second reply")]), group])
        ];
        var arrangement = new VocalArrangement(parts, settings.Lyrics, new LyricStyles(canvas.Text, settings.Lyrics));
        var cells = Assert.Single(arrangement.Passages).Panels;
        Assert.Equal(2, cells.Length);
        Assert.Contains(hold, cells[1].Lines);
        var shared = Assert.Single(cells.SelectMany(p => p.Lines), l => l.Shared);
        Assert.Contains(shared, cells[0].Lines);
        Assert.Null(arrangement.Accent(shared));
    }

    [Fact]
    public void OneSingerWithAnOverlapAndBackingKeepsTheUsersHighlight()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var options = settings.Lyrics;
        options.SingerColors = SingerStyleMode.Chart;
        options.Highlight = "#FFCC00";
        using var canvas = new Canvas(settings);
        var styles = new LyricStyles(canvas.Text, options);
        var lead = Singers[0] with { Lines = [.. Singers[0].Lines, new([new(.2, .8, "Response")])] };
        Part[] parts = [lead, Singers[2] with { Backing = true }];

        Assert.Empty(styles.Palette(parts));
        var arrangement = new VocalArrangement(parts, options, styles);
        var layout = new LyricLayout(canvas.Text, parts, settings, arrangement);
        foreach (var panel in layout.Panels(768))
            foreach (var row in panel.Rows)
                Assert.Equal(LyricStyles.Parse(options.Highlight), row.Current.Inks[0].Active.Fill);
    }

    static Phrase BilingualLine(double start, double duration = 3)
    {
        double end = start + duration;
        var note = new Syllable(start, end, "空") { Reading = [new(start, end, "そら")] };
        return new Phrase([note]) { Romanization = [new(start, end, "sora")] };
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void LaterOverlapsLeaveReadableSpaceForBilingualSoloLines(int voices)
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var options = settings.Lyrics;
        options.Layout = SingerLayout.Combined;
        options.RomanizationBelow = true;
        using var canvas = new Canvas(settings);
        var parts = Enumerable.Range(0, voices).Select(i =>
            new Part($"Voice {i}", i == 0 ? [BilingualLine(13), BilingualLine(16)] : [BilingualLine(17)])).ToArray();
        var arrangement = new VocalArrangement(parts, options, new LyricStyles(canvas.Text, options));
        var layout = new LyricLayout(canvas.Text, Assert.Single(arrangement.Passages).Panels, settings, arrangement);
        var panels = layout.Panels(540);
        Assert.True(panels[0].Scale >= .70);
        Assert.Equal(Canvas.Width / 2d, panels[0].X);
        Assert.True(panels[1].Y > panels[0].Y);
        if (voices == 3)
        {
            Assert.Equal(panels[1].Y, panels[2].Y);
            Assert.True(panels[1].X < panels[2].X);
        }
    }

    [Theory]
    [InlineData((int)SingerLayout.Combined, (int)LineTransition.Slide)]
    [InlineData((int)SingerLayout.Combined, (int)LineTransition.Fade)]
    [InlineData((int)SingerLayout.Combined, (int)LineTransition.Instant)]
    [InlineData((int)SingerLayout.Separate, (int)LineTransition.Slide)]
    [InlineData((int)SingerLayout.Separate, (int)LineTransition.Fade)]
    [InlineData((int)SingerLayout.Separate, (int)LineTransition.Instant)]
    public void TranslatedDuetKeepsBothBilingualRowsAtFullSize(int mode, int transition)
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var options = settings.Lyrics;
        options.Layout = (SingerLayout)mode;
        options.Transition = (LineTransition)transition;
        options.RomanizationBelow = true;
        options.TranslationAbove = true;
        options.Upcoming = 1;
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Begin();
        canvas.End();
        var captions = new TranslationDisplay(canvas, settings, [new(0, 9, "en", "Sky")]);
        var parts = Enumerable.Range(1, 2).Select(i => new Part($"Voice {i}",
            [BilingualLine(0), BilingualLine(3), BilingualLine(6)])).ToArray();
        var arrangement = new VocalArrangement(parts, options, new LyricStyles(canvas.Text, options));
        var layout = new LyricLayout(canvas.Text, Assert.Single(arrangement.Passages).Panels, settings, arrangement);
        double height = canvas.Height - captions.Inset;
        Assert.True(captions.Inset > 0);
        var panels = layout.Panels(height);
        Assert.Equal(2, panels.Length);
        Assert.Equal(1, panels[0].Scale);
        Assert.Equal(1, panels[1].Scale);
        double above = layout.MaxLift + layout.ReadingHeight + LyricLayout.RowSpacing / 2;
        double below = panels[0].Pitch + layout.ExtraHeight + LyricLayout.RowSpacing / 2;
        Assert.True(panels[0].Y >= above);
        Assert.True(panels[0].Y + below <= panels[1].Y - above);
        Assert.True(panels[1].Y + below <= height);

        Assert.True(layout.Panels(360)[0].Scale < 1);
        Assert.Equal(1, layout.Panels(height)[0].Scale);
    }

    [Theory]
    [InlineData((int)SingerLayout.Combined)]
    [InlineData((int)SingerLayout.Separate)]
    public void SlidingPreviewStaysInsideItsCellBesideAHeldBilingualLine(int mode)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Shadow = false, LyricJump = LyricJumpMode.Off };
        var options = settings.Lyrics;
        options.Layout = (SingerLayout)mode;
        options.RomanizationBelow = true;
        options.TranslationAbove = true;
        options.Highlighting = HighlightTransition.Instant;
        options.Zoom = 100;
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        Part[] parts = [
            new("First", [BilingualLine(0), BilingualLine(3), BilingualLine(6)]),
            new("Hold", [BilingualLine(.1, 8)])
        ];
        Translation[] captions = [new(0, 9, "en", "Sky")];
        using var lyrics = new Lyrics(canvas, parts, settings, captions);
        var translation = new TranslationDisplay(canvas, settings, captions);

        SkiaSharp.SKColor[] LowerCell(double time)
        {
            surface.Begin(SkiaSharp.SKColors.Black);
            lyrics.Draw(time);
            canvas.End();
            int middle = (int)Math.Round((canvas.Height + translation.Inset) * canvas.Scale / 2);
            return surface.Bitmap.Pixels[(middle * surface.Bitmap.Width)..];
        }

        var held = LowerCell(2.9);
        Assert.Contains(held, pixel => pixel.Green > 80 || pixel.Red > 80 || pixel.Blue > 80);
        foreach (double time in new[] { 3, 3.1, 3.25, 3.3, 3.4, 3.5, 3.01 })
            Assert.True(held.AsSpan().SequenceEqual(LowerCell(time)));
    }

    [Theory]
    [InlineData(2, 360)]
    [InlineData(3, 768)]
    [InlineData(5, 540)]
    [InlineData(9, 1080)]
    public void CombinedReservesSpaceForMovingPreviewsReadingsAndJumps(int singers, int height)
    {
        using var profile = new TestProfile();
        var settings = new Settings { LyricSize = 175, LyricJumpHeight = 100 };
        var options = settings.Lyrics;
        options.Layout = SingerLayout.Combined;
        options.Upcoming = 2;
        options.RomanizationBelow = true;
        options.ReadingSize = 80;
        using var canvas = new Canvas(settings);
        // A departing row, its successor and two upcoming lines.
        var parts = Enumerable.Range(0, singers).Select(i => new Part($"Singer {i}",
            [BilingualLine(0), BilingualLine(3), BilingualLine(6), BilingualLine(9)])).ToArray();
        var arrangement = new VocalArrangement(parts, options, new LyricStyles(canvas.Text, options));
        var layout = new LyricLayout(canvas.Text, Assert.Single(arrangement.Passages).Panels, settings, arrangement);
        var panels = layout.Panels(height);
        Assert.Equal(singers, panels.Length);
        double above = layout.ReadingHeight + LyricLayout.RowSpacing / 2;
        double pitch = layout.Spacing + layout.ReadingHeight + layout.ExtraHeight;
        // Both normal previews must fit. The third row of travel may be
        // shorter, but its visible portion must stay inside the cell too.
        Assert.True(layout.PreviewLimit >= 2 * pitch + LyricTimeline.PreviewFadeDistance - .001);
        double below = Math.Min(3 * pitch, layout.PreviewLimit) + layout.ExtraHeight + LyricLayout.RowSpacing / 2;
        for (int i = 0; i < panels.Length; i++)
        {
            var panel = panels[i];
            Assert.InRange(panel.Y - above * panel.Scale - layout.MaxLift, 0, height);
            Assert.InRange(panel.Y + below * panel.Scale, 0, height);
            for (int j = 0; j < i; j++)
            {
                var other = panels[j];
                double horizontal = (panel.Width + other.Width) * panel.Scale / 2;
                double vertical = (above + below) * panel.Scale + layout.MaxLift;
                Assert.True(Math.Abs(panel.X - other.X) >= horizontal || Math.Abs(panel.Y - other.Y) >= vertical - .001);
            }
        }
    }

    [Fact]
    public void CombinedKeepsUnlabeledSubgroupColorsDistinct()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        using var canvas = new Canvas(settings);
        var group = new Phrase([new(4, 6, "Pair")]) { Shared = true };
        var parts = Singers.Select(s => s with { Lines = [.. s.Lines, group] }).ToArray();
        parts[2] = Singers[2];
        settings.Lyrics.Layout = SingerLayout.Combined;
        var arrangement = new VocalArrangement(parts, settings.Lyrics, new LyricStyles(canvas.Text, settings.Lyrics));
        var pair = arrangement.Passages[0].Panels.SelectMany(p => p.Lines).Where(p => p.Shared);
        Assert.Equal(2, pair.Select(arrangement.Accent).Distinct().Count());
    }

    [Theory]
    [InlineData((int)LineTransition.Slide, 1, 4)]
    [InlineData((int)LineTransition.Fade, 1, 4)]
    [InlineData((int)LineTransition.Instant, 2, 4)]
    [InlineData((int)LineTransition.Slide, 1, 1)]
    [InlineData((int)LineTransition.Instant, 0, 0)]
    public void SeparateKeepsSharedWordsInBothPanelsRegardlessOfSoloPreview(int transition, int upcoming, int preview)
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        settings.Lyrics.SingerColors = SingerStyleMode.Off;
        settings.Lyrics.Transition = (LineTransition)transition;
        settings.Lyrics.Upcoming = upcoming;
        settings.Lyrics.PreviewSeconds = preview;
        settings.Lyrics.Layout = SingerLayout.Separate;
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(683, 384);

        // Same handoff as the settings preview. With singer colors off, the
        // panels should look just like two singers given the same words.
        Lyrics Duet(bool shared)
        {
            var group = new Phrase([new(4.1, 5, "Together")]) { Shared = shared };
            return new Lyrics(canvas, [
                new Part("One", [new([new(0, 3, "First")]), group, new([new(7, 9.5, "Here we go")])]),
                new Part("Two", [new([new(3, 4, "Second")]), group, new([new(8, 10, "Here we go")])])
            ], settings);
        }

        byte[] Frame(Lyrics lyrics, double time)
        {
            surface.Begin(SkiaSharp.SKColors.Black);
            lyrics.Draw(time);
            canvas.End();
            return surface.Bitmap.GetPixelSpan().ToArray();
        }

        using var expected = Duet(false);
        using var actual = Duet(true);
        foreach (double time in new[] { 3.9, 4.05, 4.6, 5.1, 4.6 })
            Assert.Equal(Frame(expected, time), Frame(actual, time));
    }

    [Fact]
    public void SharedHoldStaysInBothPanelsBeforeAndAfterAnUnpreviewedSolo()
    {
        using var profile = new TestProfile();
        var settings = new Settings { LyricJump = LyricJumpMode.Off };
        settings.Lyrics.Upcoming = 0;
        settings.Lyrics.Highlighting = HighlightTransition.Instant;
        settings.Lyrics.Zoom = 100;
        var group = new Phrase([new(1, 7, "Hold")]) { Shared = true };
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        surface.Resize(683, 384);
        using var lyrics = new Lyrics(canvas, [
            new Part("One", [group, new([new(3, 4, "Answer")])]),
            new Part("Two", [group])
        ], settings);

        byte[] Frame(double time)
        {
            surface.Begin(SkiaSharp.SKColors.Black);
            lyrics.Draw(time);
            canvas.End();
            return surface.Bitmap.GetPixelSpan().ToArray();
        }

        Assert.Equal(Frame(2), Frame(5));
    }

    [Fact]
    public void MugenKeepsDistinctChartShadesAndUsesEstablishedSingerStylesForConflictingActors()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var options = settings.Lyrics;
        options.Layout = SingerLayout.Combined;
        options.SingerColors = SingerStyleMode.Chart;
        using var canvas = new Canvas(settings);
        var chart = Ass.Read("""
            [V4+ Styles]
            Format: Name, PrimaryColour, SecondaryColour
            Style: Singer A,&H00FFFFFF,&H00FFA52B
            Style: Singer A-furigana,&H00FFFFFF,&H00FFA52B
            Style: Singer B,&H00FFFFFF,&H00FF7000
            Style: Singer B-furigana,&H00FFFFFF,&H00FF7000
            [Events]
            Comment: 0,0:00:00.00,0:00:01.00,Singer A,Singer A,0,0,0,karaoke,One
            Comment: 0,0:00:01.00,0:00:02.00,Singer B,Singer B,0,0,0,karaoke,Two
            Comment: 0,0:00:02.00,0:00:03.00,Singer B,Singer A,0,0,0,karaoke,Three
            Comment: 0,0:00:03.00,0:00:04.00,Singer A,Singer A effect,0,0,0,karaoke,Four
            """, new());

        Assert.Equal(["Singer A", "Singer B"], chart.Parts.Select(p => p.Name));
        var arrangement = new VocalArrangement(chart.Parts, options, new LyricStyles(canvas.Text, options));
        var lines = Assert.Single(arrangement.Passages[0].Panels).Lines;
        Assert.Equal(["#2BA5FF", "#0070FF", "#0070FF", "#2BA5FF"],
            lines.Select(line => $"#{arrangement.Accent(line)!.Value.ToArgb() & 0xFFFFFF:X6}"));
    }

    [Fact]
    public void SingerSymbolsStayOutsideTheWordsAndFollowTheChartPalette()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        var options = settings.Lyrics;
        using var canvas = new Canvas(settings);
        var styles = new LyricStyles(canvas.Text, options);
        var solo = new Phrase([new(1, 2, "Test")]) { SingerSymbols = "♣" };
        var pair = new Phrase([new(3, 4, "Both")])
        {
            SingerSymbols = "♣ ♦",
            Shared = true,
            GroupColor = "#C14DEB"
        };
        Part[] singers = [
            new("First", [solo, pair]) { Color = "#3C84FF" },
            new("Second", [pair]) { Color = "#FF8A00" }
        ];
        LyricLayout.Row[] Rows(Part[] parts)
        {
            var arrangement = new VocalArrangement(parts, options, styles);
            return new LyricLayout(canvas.Text, arrangement.Passages[0].Panels, settings, arrangement).Panels(768)[0].Rows;
        }

        options.SingerSymbols = SingerStyleMode.Chart;
        var separate = new VocalArrangement(singers, options, styles);
        Assert.All(separate.Passages[0].Panels, panel =>
            Assert.Equal(LyricStyles.Parse("#C14DEB"), separate.Accent(panel.Lines[^1])));
        Assert.All(Rows(singers), row => Assert.Null(row.Current.Label));
        options.Layout = SingerLayout.Combined;
        Assert.All(Rows([singers[0]]), row => Assert.Null(row.Current.Label));
        options.SingerSymbols = SingerStyleMode.Off;
        var plain = Rows(singers);
        Assert.Null(plain[0].Current.Label);
        options.SingerSymbols = SingerStyleMode.Chart;
        var marked = Rows(singers);
        Assert.Equal(plain[0].Notes, marked[0].Notes);
        Assert.Equal("♣", Assert.Single(marked[0].Current.Label!.Marks).Text);
        Assert.Equal(["♣", "♦"], marked[1].Preview.Label!.Marks.Select(mark => mark.Text));
        Assert.True(marked[0].Current.HalfWidth > plain[0].Current.HalfWidth);
        Assert.Equal(LyricStyles.Parse("#3C84FF"), marked[0].Current.Label!.Style.Fill);
        var combined = new VocalArrangement(singers, options, styles);
        var together = combined.Passages.SelectMany(p => p.Panels).SelectMany(p => p.Lines).Single(l => l.Shared);
        Assert.Equal(LyricStyles.Parse("#C14DEB"), combined.Accent(together));
        options.SingerColors = SingerStyleMode.Off;
        var uncolored = new VocalArrangement(singers, options, styles);
        Assert.Null(uncolored.Accent(pair));
        Assert.Null(uncolored.Accent(solo));
    }

    [Theory]
    [InlineData("", "H")]
    [InlineData("DejaVu Sans", "g")]
    public void SingerSymbolsCenterOnTheVisibleLetters(string font, string letter)
    {
        using var profile = new TestProfile();
        var settings = new Settings { Shadow = false, LyricJump = LyricJumpMode.Off };
        settings.Lyrics.Layout = SingerLayout.Combined;
        settings.Lyrics.Font = font;
        settings.Lyrics.Upcoming = 0;
        settings.Lyrics.Zoom = 100;
        Part[] parts = [
            new("First", [new([new(1, 3, letter)]) { SingerSymbols = "● ★ ▲ ♥" }]),
            new("Second", [new([new(10, 12, "Later")])])
        ];
        using var canvas = new Canvas(settings);
        using var surface = new TestSurface(canvas);
        using var lyrics = new Lyrics(canvas, parts, settings);
        surface.Begin(SkiaSharp.SKColors.Black);
        lyrics.Draw(2);
        canvas.End();

        // Blank columns separate the four marks and the letter. Compare their visible centers.
        var pixels = surface.Bitmap.Pixels;
        var visible = Enumerable.Range(0, pixels.Length)
            .Where(i => pixels[i] is { Red: > 90 } or { Green: > 90 } or { Blue: > 90 });
        var shapes = new List<List<int>>();
        int previous = -2;
        foreach (int i in visible.OrderBy(i => i % Canvas.Width))
        {
            int x = i % Canvas.Width;
            if (x > previous + 1)
                shapes.Add([]);
            shapes[^1].Add(i / Canvas.Width);
            previous = x;
        }
        Assert.Equal(5, shapes.Count);
        var centers = shapes.Select(rows => (rows.Min() + rows.Max()) / 2d).ToArray();
        Assert.All(centers[..^1], y => Assert.InRange(Math.Abs(y - centers[^1]), 0, 2));
    }

    [Fact]
    public void GeneratedSymbolsKeepTheirSingerThroughHandoffsAndSharedLines()
    {
        using var profile = new TestProfile();
        using var canvas = new Canvas(new Settings());
        var options = new LyricPreferences { SingerSymbols = SingerStyleMode.Chart };
        var styles = new LyricStyles(canvas.Text, options);
        var duet = new Phrase([new(5, 6, "Duet")]) { Shared = true };
        var all = new Phrase([new(10, 11, "All")]) { Shared = true };
        Part[] cast = [
            new("First", [new([new(0, 1.03, "Start")]), duet, new([new(8, 9, "Return")]), all]),
            new("Second", [new([new(1, 2, "Marked")]) { SingerSymbols = "●" }, all]),
            new("Third", [new([new(1, 2, "Overlap")]), duet, all]),
            new("Backing", [new([new(4, 5, "Echo")])]) { Backing = true }
        ];
        var chart = new VocalArrangement(cast, options, styles);
        Assert.True(chart.Combined);
        Assert.Equal("●", chart.Symbols(cast[1].Lines[0]));
        Assert.Null(chart.Symbols(cast[2].Lines[0]));
        Assert.Single(SingerSymbols.Assign(cast, options));

        options.SingerSymbols = SingerStyleMode.ChartAndGenerated;
        var names = SingerSymbols.Assign(cast, options);
        Assert.Equal(3, names.Values.Distinct().Count());
        Assert.Equal("●", names[cast[1]]);
        Assert.False(names.ContainsKey(cast[3]));
        var stage = new VocalArrangement(cast, options, styles);
        var lines = stage.Passages.SelectMany(p => p.Panels).SelectMany(p => p.Lines)
            .ToLookup(l => l.Notes[0].Text);
        Assert.Equal(names[cast[0]], stage.Symbols(Assert.Single(lines["Start"])));
        Assert.Equal(names[cast[0]], stage.Symbols(Assert.Single(lines["Return"])));
        Assert.Equal("●", stage.Symbols(Assert.Single(lines["Marked"])));
        Assert.Equal(names[cast[2]], stage.Symbols(Assert.Single(lines["Overlap"])));
        Assert.Null(stage.Symbols(Assert.Single(lines["Echo"])));
        Assert.Equal(2, lines["Duet"].Count());
        Assert.All(lines["Duet"], l => Assert.Equal($"{names[cast[0]]} {names[cast[2]]}", stage.Symbols(l)));
        Assert.Equal($"{names[cast[0]]} ● {names[cast[2]]}", stage.Symbols(Assert.Single(lines["All"])));
        Assert.Empty(cast[0].Lines[0].SingerSymbols);

        options.Layout = SingerLayout.Separate;
        Assert.Empty(SingerSymbols.Assign(cast, options));
        var separate = new VocalArrangement(cast, options, styles);
        Assert.Null(separate.Symbols(cast[1].Lines[0]));
        options.Layout = SingerLayout.Combined;
        Assert.Empty(SingerSymbols.Assign([cast[1], cast[3]], options));
    }

    [Fact]
    public void EmphasisCanBeDisabledAsOneSetting()
    {
        using var profile = new TestProfile();
        var settings = new Settings();
        settings.Lyrics.Weight = 400;
        using var canvas = new Canvas(settings);
        var styles = new LyricStyles(canvas.Text, settings.Lyrics);
        var note = new Syllable(0, 1, "Test", Italic: true, Bold: true, Underline: true);
        LyricStyles.Ink Resolve() => styles.Resolve(null, false, note, styles.Theme(false), false);
        var marked = Resolve();
        Assert.True(marked.Italic && marked.Normal.Underline && marked.Active.Underline);
        Assert.Equal(700, marked.Normal.Weight);
        settings.Lyrics.TextEmphasis = false;
        var plain = Resolve();
        Assert.False(plain.Italic || plain.Normal.Underline || plain.Active.Underline);
        Assert.Equal(400, plain.Normal.Weight);
    }
}
