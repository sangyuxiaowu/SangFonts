using System.Buffers.Binary;

namespace Sang.Fonts.Tests;

public sealed class FontInfoTests
{
    [Theory]
    [InlineData("latin/fixture-cff.otf", 30, 0x41, 3, 528)]
    [InlineData("latin/base.ttf", 104, 0x20, 1, 600)]
    public void ExposesGlyphsInOrderWithUnicodeAndMetrics(
        string fileName, int count, int codePoint, int glyphId, ushort advance)
    {
        var font = SfntFont.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName)));

        var info = FontInfo.Read(font);

        Assert.Equal(count, info.Glyphs.Count);
        Assert.Equal(glyphId, info.Glyphs[glyphId].GlyphId);
        Assert.Equal(fileName.EndsWith("fixture-cff.otf", StringComparison.Ordinal)
            ? "uni0041" : "space", info.Glyphs[glyphId].Name);
        Assert.Equal(fileName.EndsWith("fixture-cff.otf", StringComparison.Ordinal)
            ? "uni0032" : "uni0021", info.Glyphs[2].Name);
        Assert.Contains(codePoint, info.Glyphs[glyphId].CodePoints);
        Assert.Equal(advance, info.Glyphs[glyphId].Metrics.AdvanceWidth);
        Assert.Empty(info.Glyphs[0].CodePoints);
    }

    [Fact]
    public void ReadsPostFormat1AndFormat25GlyphNames()
    {
        var font = SfntFont.Read(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.ttf")));
        var postHeader = font.GetTable("post").Span[..32].ToArray();

        BinaryPrimitives.WriteUInt32BigEndian(postHeader, 0x00010000);
        var format1Info = FontInfo.Read(font.WithTable("post", postHeader));
        Assert.Equal(".notdef", format1Info.Glyphs[0].Name);
        Assert.Equal(".null", format1Info.Glyphs[1].Name);

        var glyphCount = FontMetrics.Read(font).GlyphCount;
        var postFormat25 = new byte[34 + glyphCount];
        postHeader.CopyTo(postFormat25, 0);
        BinaryPrimitives.WriteUInt32BigEndian(postFormat25, 0x00025000);
        BinaryPrimitives.WriteUInt16BigEndian(postFormat25.AsSpan(32), (ushort)glyphCount);
        postFormat25[34 + 1] = 0xff;
        var format25Info = FontInfo.Read(font.WithTable("post", postFormat25));

        Assert.Equal(".notdef", format25Info.Glyphs[0].Name);
        Assert.Equal(".notdef.1", format25Info.Glyphs[1].Name);
        Assert.Equal("space", format25Info.Glyphs[3].Name);
    }

    [Fact]
    public void MakesDuplicatePostFormat2GlyphNamesUnique()
    {
        var font = SfntFont.Read(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.ttf")));
        var post = font.GetTable("post").ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(post.AsSpan(36), 0);

        var info = FontInfo.Read(font.WithTable("post", post));

        Assert.Equal(".notdef", info.Glyphs[0].Name);
        Assert.Equal(".notdef.1", info.Glyphs[1].Name);
    }

    [Fact]
    public void ReturnsNullNamesWhenPostFormat3OmitsThem()
    {
        var font = SfntFont.Read(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.ttf")));
        var post = font.GetTable("post").Span[..32].ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(post, 0x00030000);

        var info = FontInfo.Read(font.WithTable("post", post));

        Assert.All(info.Glyphs, glyph => Assert.Null(glyph.Name));
    }

    [Fact]
    public void ExposesSymbolMappingsAsSymbolCodes()
    {
        var font = SfntFont.Read(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.ttf")));

        var symbolFont = font.WithTable("cmap", CharacterMapTests.SymbolCmap());
        var info = FontInfo.Read(symbolFont, 4096, 2);

        Assert.True(info.Characters.IsSymbol);
        Assert.Contains(0xF041, info.Glyphs[6].CodePoints);
        Assert.Throws<NotSupportedException>(() => FontInfo.Read(symbolFont, 4096, 1));
    }

    [Fact]
    public void RejectsMappingsThatReferenceMissingGlyphs()
    {
        var font = SfntFont.Read(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "fixture-cff.otf")));
        var maxp = font.GetTable("maxp").ToArray();
        maxp[4] = 0;
        maxp[5] = 1;
        var hhea = font.GetTable("hhea").ToArray();
        hhea[34] = 0;
        hhea[35] = 1;

        var invalid = font.WithTable("maxp", maxp).WithTable("hhea", hhea);

        Assert.Throws<InvalidDataException>(() => FontInfo.Read(invalid));
    }
}
