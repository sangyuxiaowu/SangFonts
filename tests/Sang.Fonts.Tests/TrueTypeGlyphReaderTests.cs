using System.Buffers.Binary;

namespace Sang.Fonts.Tests;

public sealed class TrueTypeGlyphReaderTests
{
    [Fact]
    public void ReadsSimpleQuadraticGlyphAndImplicitPoints()
    {
        var reader = new TrueTypeGlyphReader(LoadFont());

        var outline = reader.ReadGlyph(2);

        Assert.Equal(104, reader.GlyphCount);
        Assert.Equal(2, outline.Contours.Count);
        var contour = outline.Contours[0];
        Assert.Equal(new FontPoint(301, 11), contour.Start);
        Assert.Equal(new QuadraticSegment(new FontPoint(282, 0), new FontPoint(260.5, 0.5)), contour.Segments[0]);
        Assert.Equal(new QuadraticSegment(new FontPoint(239, 1), new FontPoint(224, 11)), contour.Segments[1]);
        Assert.Equal(contour.Start, contour.Segments[^1].End);
    }

    [Fact]
    public void ReadsEmptyGlyphAndRejectsOutOfRangeIds()
    {
        var reader = new TrueTypeGlyphReader(LoadFont());

        Assert.Empty(reader.ReadGlyph(1).Contours);
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.ReadGlyph(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.ReadGlyph(reader.GlyphCount));
    }

    [Fact]
    public void EmptyGlyphInstructionsAreDetectedAndTruncationIsRejected()
    {
        var source = FontEditor.Create(1000, "Empty Glyph", 800, -200).BuildTrueType();
        var loca = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(4), 13);
        var glyf = new byte[13];
        BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(10), 1);
        glyf[12] = 0x18;
        var font = source.WithTable("loca", loca).WithTable("glyf", glyf);
        var reader = new TrueTypeGlyphReader(font);

        Assert.Empty(reader.ReadGlyph(0).Contours);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font));

        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(4), 12);
        var truncated = new TrueTypeGlyphReader(font.WithTable("loca", loca));
        Assert.Throws<InvalidDataException>(() => truncated.ReadGlyph(0));
    }

    [Fact]
    public void RejectsInvalidLocaOffsets()
    {
        var font = LoadFont();
        var loca = font.GetTable("loca").ToArray();
        var head = font.GetTable("head").Span;
        if (BinaryPrimitives.ReadInt16BigEndian(head[50..]) == 0)
        {
            BinaryPrimitives.WriteUInt16BigEndian(loca.AsSpan(2), ushort.MaxValue);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(4), uint.MaxValue);
        }

        Assert.Throws<InvalidDataException>(() => new TrueTypeGlyphReader(font.WithTable("loca", loca)));
    }

    [Fact]
    public void ReadsCompositeTransformsAndPointAttachment()
    {
        var font = LoadFont();
        var original = new TrueTypeGlyphReader(font);
        var firstChild = original.ReadGlyph(3);
        var secondChild = original.ReadGlyph(4);
        var reader = new TrueTypeGlyphReader(WithComposite(font, 3));

        var outline = reader.ReadGlyph(2);

        Assert.Equal(firstChild.Contours.Count + secondChild.Contours.Count, outline.Contours.Count);
        var firstStart = firstChild.Contours[0].Start;
        var expected = new FontPoint(firstStart.X * 0.5 + 20, firstStart.X * 0.25 + firstStart.Y - 30);
        Assert.Equal(expected, outline.Contours[0].Start);
        Assert.Equal(expected, outline.Contours[firstChild.Contours.Count].Start);
    }

    [Fact]
    public void RejectsRecursiveCompositeGlyphs()
    {
        var reader = new TrueTypeGlyphReader(WithComposite(LoadFont(), 2));

        Assert.Throws<InvalidDataException>(() => reader.ReadGlyph(2));
    }

    [Fact]
    public void RejectsExcessiveCompositeExpansionEvenWhenComponentsAreEmpty()
    {
        const int levels = 11;
        const int components = 4;
        var glyf = new byte[levels * (10 + components * 6)];
        var loca = new byte[(levels + 2) * 4];
        for (var glyphId = 0; glyphId < levels; glyphId++)
        {
            var start = glyphId * (10 + components * 6);
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(glyphId * 4), (uint)start);
            BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start), -1);
            for (var component = 0; component < components; component++)
            {
                var entry = glyf.AsSpan(start + 10 + component * 6);
                BinaryPrimitives.WriteUInt16BigEndian(entry, (ushort)(0x0002 | (component < components - 1 ? 0x0020 : 0)));
                BinaryPrimitives.WriteUInt16BigEndian(entry[2..], (ushort)(glyphId + 1));
            }
        }

        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(levels * 4), (uint)glyf.Length);
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan((levels + 1) * 4), (uint)glyf.Length);
        var font = LoadFont();
        var head = font.GetTable("head").ToArray();
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1);
        var maxp = font.GetTable("maxp").ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4), levels + 1);
        var reader = new TrueTypeGlyphReader(font.WithTable("head", head)
            .WithTable("maxp", maxp).WithTable("glyf", glyf).WithTable("loca", loca));

        Assert.Throws<NotSupportedException>(() => reader.ReadGlyph(0));
        Assert.Empty(reader.ReadGlyph(levels).Contours);
    }

    [Theory]
    [InlineData(60, false)]
    [InlineData(61, true)]
    public void BoundsPointWorkInDeepCompositeGlyphs(int levels, bool exceedsLimit)
    {
        const int compositeLength = 16;
        const int simpleLength = 14 + 512;
        var glyf = new byte[levels * compositeLength + simpleLength];
        var loca = new byte[(levels + 2) * 4];
        for (var glyphId = 0; glyphId < levels; glyphId++)
        {
            var start = glyphId * compositeLength;
            BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(glyphId * 4), (uint)start);
            BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(start), -1);
            BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(start + 10), 0x0002);
            BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(start + 12), (ushort)(glyphId + 1));
        }

        var simpleStart = levels * compositeLength;
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(levels * 4), (uint)simpleStart);
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan((levels + 1) * 4), (uint)glyf.Length);
        BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(simpleStart), 1);
        BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(simpleStart + 10), 65534);
        for (var group = 0; group < 256; group++)
        {
            glyf[simpleStart + 14 + group * 2] = 0x39;
            glyf[simpleStart + 15 + group * 2] = group == 255 ? (byte)254 : byte.MaxValue;
        }

        var font = LoadFont();
        var head = font.GetTable("head").ToArray();
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1);
        var maxp = font.GetTable("maxp").ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4), (ushort)(levels + 1));
        var reader = new TrueTypeGlyphReader(font.WithTable("head", head)
            .WithTable("maxp", maxp).WithTable("glyf", glyf).WithTable("loca", loca));

        if (exceedsLimit)
        {
            Assert.Throws<NotSupportedException>(() => reader.ReadGlyph(0));
        }
        else
        {
            Assert.Single(reader.ReadGlyph(0).Contours);
        }
    }

    [Fact]
    public void ScalesCompositeOffsetOnlyWhenFlagged()
    {
        var font = LoadFont();
        var child = new TrueTypeGlyphReader(font).ReadGlyph(3).Contours[0].Start;
        var reader = new TrueTypeGlyphReader(WithComposite(font, 3, 0x08A3));

        var start = reader.ReadGlyph(2).Contours[0].Start;

        Assert.Equal(new FontPoint(child.X * 0.5 + 10, child.X * 0.25 + child.Y - 25), start);
    }

    private static SfntFont WithComposite(SfntFont font, ushort firstGlyph, ushort firstFlags = 0x00A3)
    {
        var glyf = font.GetTable("glyf").ToArray();
        var loca = font.GetTable("loca").Span;
        var head = font.GetTable("head").Span;
        var offset = BinaryPrimitives.ReadInt16BigEndian(head[50..]) == 0
            ? BinaryPrimitives.ReadUInt16BigEndian(loca[4..]) * 2
            : checked((int)BinaryPrimitives.ReadUInt32BigEndian(loca[8..]));
        var end = BinaryPrimitives.ReadInt16BigEndian(head[50..]) == 0
            ? BinaryPrimitives.ReadUInt16BigEndian(loca[6..]) * 2
            : checked((int)BinaryPrimitives.ReadUInt32BigEndian(loca[12..]));
        var composite = glyf.AsSpan(offset, end - offset);
        composite.Clear();
        BinaryPrimitives.WriteInt16BigEndian(composite, -1);
        BinaryPrimitives.WriteUInt16BigEndian(composite[10..], firstFlags);
        BinaryPrimitives.WriteUInt16BigEndian(composite[12..], firstGlyph);
        BinaryPrimitives.WriteInt16BigEndian(composite[14..], 20);
        BinaryPrimitives.WriteInt16BigEndian(composite[16..], -30);
        BinaryPrimitives.WriteInt16BigEndian(composite[18..], 8192);
        BinaryPrimitives.WriteInt16BigEndian(composite[20..], 4096);
        BinaryPrimitives.WriteInt16BigEndian(composite[22..], 0);
        BinaryPrimitives.WriteInt16BigEndian(composite[24..], 16384);
        BinaryPrimitives.WriteUInt16BigEndian(composite[26..], 0x0001);
        BinaryPrimitives.WriteUInt16BigEndian(composite[28..], 4);
        BinaryPrimitives.WriteUInt16BigEndian(composite[30..], 0);
        BinaryPrimitives.WriteUInt16BigEndian(composite[32..], 0);
        return font.WithTable("glyf", glyf);
    }

    private static SfntFont LoadFont() =>
        SfntFont.Read(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "base.ttf")));
}
