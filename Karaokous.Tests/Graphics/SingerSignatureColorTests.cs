namespace Karaokous.Tests;

/// <summary>Checks name matching and the priority of chart, signature and generated colors.</summary>
public sealed class SingerSignatureColorTests
{
    [Theory]
    [InlineData("Hatsune Miku", "初音ミク", "ＭＩＫＵ", "#39D6D1")]
    [InlineData("Rin Kagamine", "鏡音リン", "Rin V4X Power", "#FFCA32")]
    [InlineData("Kagamine Len", "鏡音レン", "P3: Len", "#FFF261")]
    [InlineData("Megurine Luka", "巡音ルカ", "Luka", "#FF92C2")]
    [InlineData("KAITO", "カイト", "kaito V3", "#528DFF")]
    [InlineData("MEIKO", "メイコ", "Meiko [Down]", "#F35A45")]
    [InlineData("GUMI", "グミ", "Megpoid", "#84DD55")]
    [InlineData("Kamui Gakupo", "神威がくぽ", "Gackpoid", "#A67AFF")]
    [InlineData("Teto Kasane", "重音ﾃﾄ", "Kasane Teto (重音テト)", "#FF394C")]
    [InlineData("Zundamon", "ずんだもん", "VOICEVOX:ずんだもん", "#AAE34C")]
    public void RecognizesNamesAndAliases(string name, string japanese, string alias, string hex)
    {
        var expected = LyricStyles.Parse(hex);
        Assert.Equal(expected, SingerSignatureColors.Find(name));
        Assert.Equal(expected, SingerSignatureColors.Find(japanese));
        Assert.Equal(expected, SingerSignatureColors.Find(alias));
    }

    [Theory]
    [InlineData("Karin")]
    [InlineData("Lenore")]
    [InlineData("Rin & Len")]
    [InlineData("Miku / Teto")]
    [InlineData("P1")]
    [InlineData("Miku Smith")]
    [InlineData("Stumdamon")]
    public void DoesNotGuessFromPartOfANameOrAGroup(string name) =>
        Assert.Null(SingerSignatureColors.Find(name));

    [Fact]
    public void ChartAndGeneratedReservesChartColorsThenRecognizedSingersBeforeGeneratingTheRest()
    {
        using var profile = new TestProfile();
        using var type = new Typography("default");
        var options = new LyricPreferences { SingerColors = SingerStyleMode.ChartAndGenerated };
        var styles = new LyricStyles(type.StyleFor, options);
        Part unknown = new("P1", []);
        Part miku = new("Miku", [new([new(1, 4, "Hold")]), new([new(2, 3, "Response")])]);
        Part rin = new("Rin", []);
        Part len = new("Len", []);
        Part teto = new("Teto", []) { Color = "#39D6D1" };
        Part[] cast = [unknown, miku, rin, len, teto];

        var colors = styles.Palette(cast);
        Assert.Equal(LyricStyles.Parse(teto.Color), colors[teto]);
        Assert.NotEqual(colors[teto], colors[miku]);
        Assert.Equal(SingerSignatureColors.Find("Rin"), colors[rin]);
        Assert.Equal(SingerSignatureColors.Find("Len"), colors[len]);
        Assert.Equal(5, colors.Values.Distinct().Count());
        Assert.Empty(styles.Palette([miku]));
        options.SingerColors = SingerStyleMode.Off;
        Assert.Empty(styles.Palette(cast));
    }

    [Fact]
    public void ChartModeOnlyUsesSignatureFallbacksInCombinedLayout()
    {
        using var profile = new TestProfile();
        using var type = new Typography("default");
        var options = new LyricPreferences { SingerColors = SingerStyleMode.Chart };
        var styles = new LyricStyles(type.StyleFor, options);
        var parts = UltraStar.Read("""
            #BPM:120
            #P1:初音ミク
            #P2:Kasane Teto SV
            P1
            : 0 4 0 First
            P2
            : 6 4 0 Second
            E
            """, new()).Parts;

        Assert.Equal(2, parts.Length);
        Assert.Empty(styles.Palette(parts));
        options.Layout = SingerLayout.Combined;
        var colors = styles.Palette(parts);
        var stage = new VocalArrangement(parts, options, styles);
        Assert.Equal(SingerSignatureColors.Find("Miku"), colors[parts[0]]);
        Assert.Equal(SingerSignatureColors.Find("Teto"), colors[parts[1]]);
        foreach (var part in parts)
            Assert.Equal(colors[part], stage.Accent(part.Lines[0]));
    }
}
