using System.Buffers.Binary;

namespace Sang.Fonts.Tests;

public sealed class FontMetricsTests
{
    [Theory]
    [InlineData("latin/fixture-cff.otf", 30, 947, -446, 638, 50)]
    [InlineData("latin/base.ttf", 104, 860, -260, 600, 0)]
    public void ReadsFontAndGlyphMetricsFromRealFonts(
        string fileName, int glyphCount, int ascender, int descender, ushort advance, short bearing)
    {
        var font = LoadFont(fileName);

        var metrics = FontMetrics.Read(font);

        Assert.Equal(1000, metrics.UnitsPerEm);
        Assert.Equal(glyphCount, metrics.GlyphCount);
        Assert.Equal(ascender, metrics.Ascender);
        Assert.Equal(descender, metrics.Descender);
        Assert.Equal(0, metrics.LineGap);
        Assert.Equal(new GlyphMetrics(advance, bearing), metrics.GetGlyphMetrics(1));
    }

    [Fact]
    public void ReadsBearingsAfterLastLongMetric()
    {
        var metrics = FontMetrics.Read(LoadFont("latin/base.ttf"));

        Assert.Equal(new GlyphMetrics(600, 211), metrics.GetGlyphMetrics(2));
        Assert.Equal(new GlyphMetrics(600, 177), metrics.GetGlyphMetrics(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => metrics.GetGlyphMetrics(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => metrics.GetGlyphMetrics(metrics.GlyphCount));
    }

    [Fact]
    public void RejectsMissingOrTruncatedTables()
    {
        var font = LoadFont("latin/fixture-cff.otf");
        Assert.Throws<InvalidDataException>(() => FontMetrics.Read(font.WithoutTable("head")));
        Assert.Throws<InvalidDataException>(() => FontMetrics.Read(font.WithTable("hmtx", new byte[4])));
    }

    [Fact]
    public void RejectsInvalidHorizontalMetricCount()
    {
        var font = LoadFont("latin/fixture-cff.otf");
        var hhea = font.GetTable("hhea").ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), 31);

        Assert.Throws<InvalidDataException>(() => FontMetrics.Read(font.WithTable("hhea", hhea)));
    }

    private static SfntFont LoadFont(string fileName) =>
        SfntFont.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName)));
}
