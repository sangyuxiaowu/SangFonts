using System.Buffers.Binary;

namespace Sang.Fonts.Tests;

public sealed class Woff2CodecTests
{
    [Fact]
    public void DecodesNullTransformedCffFontFromFontTools()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("base.otf")));
        var woff2 = File.ReadAllBytes(FixturePath("base.woff2"));

        var decoded = Woff2Codec.Decode(woff2);

        Assert.Equal(source.TableTags.Order(), decoded.TableTags.Order());
        Assert.True(decoded.GetTable("CFF ").Length > 0);
        Assert.Equal(FontMetrics.Read(source).GlyphCount, FontMetrics.Read(decoded).GlyphCount);
    }

    [Fact]
    public void DecodesTransformedTrueTypeFontFromFontTools()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("base.ttf")));
        var woff2 = File.ReadAllBytes(FixturePath("base-ttf.woff2"));

        var decoded = Woff2Codec.Decode(woff2);

        Assert.Equal(source.TableTags.Order(), decoded.TableTags.Order());
        Assert.Equal(FontMetrics.Read(source).GlyphCount, FontMetrics.Read(decoded).GlyphCount);
        AssertEquivalentTrueTypeOutlines(source, decoded);
    }

    [Fact]
    public void RejectsUnsupportedGlyfTransformVersions()
    {
        var data = new byte[51];
        WriteHeader(data, 0x00010000, 1);
        data[48] = 74;
        data[49] = 1;
        data[50] = 1;

        Assert.Throws<NotSupportedException>(() => Woff2Codec.Decode(data));
    }

    [Fact]
    public void RejectsNonCanonicalBase128Lengths()
    {
        var data = new byte[50];
        WriteHeader(data, 0x00010000, 1);
        data[48] = 0;
        data[49] = 0x80;

        Assert.Throws<InvalidDataException>(() => Woff2Codec.Decode(data));
    }

    [Fact]
    public void RejectsCollectionFonts()
    {
        var data = new byte[48];
        WriteHeader(data, 0x74746366, 0);

        Assert.Throws<NotSupportedException>(() => Woff2Codec.Decode(data));
    }

    [Fact]
    public void RejectsOptionalBlocksOutsideTheFile()
    {
        var data = new byte[50];
        WriteHeader(data, 0x00010000, 1);
        data[48] = 1;
        data[49] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(28), 52);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(32), 4);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(36), 4);

        Assert.Throws<InvalidDataException>(() => Woff2Codec.Decode(data));
    }

    [Fact]
    public void RejectsNonAsciiCustomTableTags()
    {
        var data = new byte[53];
        WriteHeader(data, 0x00010000, 1);
        data[48] = 63;
        data[49] = 0xFF;

        Assert.Throws<InvalidDataException>(() => Woff2Codec.Decode(data));
    }

    [Theory]
    [InlineData("base.ttf")]
    [InlineData("base.otf")]
    public void EncodesAndDecodesFontWithNullTransforms(string fileName)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath(fileName)));
        var encoded = Woff2Codec.Encode(source);

        Assert.Equal(0x774F4632u, BinaryPrimitives.ReadUInt32BigEndian(encoded));
        var decoded = Woff2Codec.Decode(encoded);
        Assert.Equal(source.TableTags.Order(), decoded.TableTags.Order());
        Assert.Equal(FontMetrics.Read(source).GlyphCount, FontMetrics.Read(decoded).GlyphCount);
        foreach (var tag in source.TableTags.Where(tag => tag is not ("head" or "glyf" or "loca")))
        {
            Assert.Equal(source.GetTable(tag).ToArray(), decoded.GetTable(tag).ToArray());
        }

        if (source.OutlineKind == GlyphOutlineKind.TrueType)
        {
            AssertEquivalentTrueTypeOutlines(source, decoded);
        }
    }

    [Fact]
    public void EncodesBaseTrueTypeFontWithinTheNineteenKbBaseline()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("base.ttf")));
        var encoded = Woff2Codec.Encode(source);

        Assert.True(encoded.Length <= 19_008, $"Encoded size was {encoded.Length} bytes.");
    }

    [Theory]
    [InlineData("base-ttf.woff2")]
    [InlineData("base.woff2")]
    public void EnforcesConfigurableDecompressedSize(string fileName)
    {
        var data = File.ReadAllBytes(FixturePath(fileName));
        var size = Woff2Codec.Decode(data).ToArray().Length;
        Assert.Equal(size, Woff2Codec.Decode(data, size).ToArray().Length);
        var error = Assert.Throws<InvalidDataException>(() => Woff2Codec.Decode(data, size - 1));
        Assert.Contains("reconstructed SFNT", error.Message);
        Assert.Throws<ArgumentOutOfRangeException>(() => Woff2Codec.Decode(data, 0));
    }

    [Fact]
    public void RejectsLargeDeclaredDecompressedStreamBeforeAllocating()
    {
        var data = new byte[54];
        WriteHeader(data, 0x00010000, 1);
        data[48] = 1;
        data[49] = 0x81;
        data[50] = 0xEF;
        data[51] = 0xB5;
        data[52] = 0xCA;
        data[53] = 0;

        var error = Assert.Throws<InvalidDataException>(() => Woff2Codec.Decode(data));

        Assert.Contains("size limit", error.Message);
    }

    private static string FixturePath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", name);

    private static void AssertEquivalentTrueTypeOutlines(SfntFont source, SfntFont decoded)
    {
        var sourceReader = new TrueTypeGlyphReader(source);
        var decodedReader = new TrueTypeGlyphReader(decoded);
        for (var glyphId = 0; glyphId < sourceReader.GlyphCount; glyphId++)
        {
            var sourceOutline = sourceReader.ReadGlyph(glyphId);
            var decodedOutline = decodedReader.ReadGlyph(glyphId);
            Assert.Equal(sourceOutline.Contours.Count, decodedOutline.Contours.Count);
            for (var contour = 0; contour < sourceOutline.Contours.Count; contour++)
            {
                Assert.Equal(sourceOutline.Contours[contour].Start, decodedOutline.Contours[contour].Start);
                Assert.Equal(sourceOutline.Contours[contour].Segments, decodedOutline.Contours[contour].Segments);
            }
        }
    }

    private static void WriteHeader(byte[] data, uint flavor, ushort tableCount)
    {
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x774F4632);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), flavor);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(8), (uint)data.Length);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), tableCount);
    }
}
