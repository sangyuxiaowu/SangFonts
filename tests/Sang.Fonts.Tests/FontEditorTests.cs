using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts.Tests;

public sealed class FontEditorTests
{
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    public void BoundsAggregateOutlineWorkAcrossGlyphs(bool trueType, int requiredWork)
    {
        var source = FontEditor.Create(1000, "Work Budget", 800, -200);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        var font = trueType ? source.BuildTrueType() : source.BuildOpenTypeCff();

        Assert.Equal(2, FontEditor.From(font, requiredWork).GlyphCount);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font, requiredWork - 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => FontEditor.From(font, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => FontEditor.From(font, default));
    }

    [Fact]
    public void AggregateOutlineWorkIncludesTrueTypePoints()
    {
        var source = FontEditor.Create(1000, "Point Budget", 800, -200);
        source.AddGlyph(Box(), 600, 0);

        Assert.Throws<NotSupportedException>(() => FontEditor.From(source.BuildTrueType(), 2));
    }

    [Fact]
    public void NameResourceLimitFlowsThroughFontInfoAndEditor()
    {
        var font = FontEditor.Create(1000, "Limits", 800, -200).BuildTrueType();
        Assert.Throws<NotSupportedException>(() => FontInfo.Read(font, 1));
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font, 100, 1));
        Assert.Single(FontInfo.Read(font, 4096).Glyphs);
        Assert.Equal(1, FontEditor.From(font, 100, 4096).GlyphCount);
    }

    [Fact]
    public void PreservesStaticGdefGlyphClassesWithoutChangingGlyphOrder()
    {
        var source = FontEditor.Create(1000, "Gdef Classes", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var gdef = new byte[20];
        BinaryPrimitives.WriteUInt32BigEndian(gdef, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(4), 12);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(18), 1);
        var editor = FontEditor.From(source.BuildTrueType().WithTable("GDEF", gdef));

        editor.ReplaceGlyphOutline(1, Box());
        editor.AddGlyph(Box(), 600, 0);
        Assert.Throws<NotSupportedException>(() => editor.RemoveGlyph(1));
        Assert.Equal(gdef, editor.BuildTrueType().GetTable("GDEF").ToArray());
        Assert.Equal(gdef, editor.BuildOpenTypeCff().GetTable("GDEF").ToArray());
    }

    [Fact]
    public void PreservesCoordinateLigatureCaretsAndProtectsReferencedGlyphs()
    {
        var source = FontEditor.Create(1000, "Gdef Carets", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var gdef = CoordinateLigatureCarets();
        var editor = FontEditor.From(source.BuildTrueType().WithTable("GDEF", gdef));

        Assert.Throws<NotSupportedException>(() => editor.ReplaceGlyphOutline(1, Box()));
        Assert.Throws<NotSupportedException>(() => editor.SetGlyphMetrics(1, 601, 0));
        editor.SetGlyphMetrics(1, 600, 0);
        editor.ReplaceGlyphOutline(2, Box());
        editor.SetGlyphMetrics(2, 601, 0);
        editor.AddGlyph(Box(), 600, 0);
        Assert.Throws<NotSupportedException>(() => editor.RemoveGlyph(2));
        Assert.Equal(gdef, editor.BuildTrueType().GetTable("GDEF").ToArray());
        Assert.Equal(gdef, editor.BuildOpenTypeCff().GetTable("GDEF").ToArray());
    }

    [Fact]
    public void RejectsUnsupportedOrMalformedGdefLigatureCarets()
    {
        var source = FontEditor.Create(1000, "Gdef Caret Validation", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var gdef = CoordinateLigatureCarets();

        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(28), 2);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GDEF", gdef)));
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(28), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(22), 2);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", gdef)));
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(16), 0);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", gdef)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void PreservesDeviceAdjustedLigatureCarets(int deltaFormat)
    {
        var source = FontEditor.Create(1000, "Gdef Device Carets", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var valuesPerWord = 16 >> deltaFormat;
        var words = (9 + valuesPerWord - 1) / valuesPerWord;
        var data = new byte[40 + words * 2];
        CoordinateLigatureCarets().CopyTo(data, 0);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), 3);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(32), 6);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(34), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 18);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), (ushort)deltaFormat);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(40), 0x1234);

        var editor = FontEditor.From(font.WithTable("GDEF", data));
        Assert.Throws<NotSupportedException>(() => editor.ReplaceGlyphOutline(1, Box()));
        Assert.Throws<NotSupportedException>(() => editor.SetGlyphMetrics(1, 601, 0));
        Assert.Equal(data, editor.BuildTrueType().GetTable("GDEF").ToArray());
        Assert.Equal(data, editor.BuildOpenTypeCff().GetTable("GDEF").ToArray());
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", data[..^1])));
    }

    [Fact]
    public void RejectsInvalidGdefCaretDevices()
    {
        var source = FontEditor.Create(1000, "Gdef Device Validation", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var data = new byte[42];
        CoordinateLigatureCarets().CopyTo(data, 0);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), 3);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", data)));

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(32), 6);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(34), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 11);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), 1);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", data)));

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), 0x8000);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GDEF", data)));
    }

    [Fact]
    public void PreservesGdefMarkGlyphSetsWith32BitCoverageOffsets()
    {
        var source = FontEditor.Create(1000, "Gdef Mark Sets", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var data = new byte[70010];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010002);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 2);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(18), 12);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(22), 69986);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(26), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(30), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(70000), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(70002), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(70004), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(70006), 2);
        var font = source.BuildTrueType();
        var editor = FontEditor.From(font.WithTable("GDEF", data));

        editor.AddGlyph(Box(), 600, 0);
        Assert.Throws<NotSupportedException>(() => editor.RemoveGlyph(1));
        Assert.Equal(data, editor.BuildTrueType().GetTable("GDEF").ToArray());
        Assert.Equal(data, editor.BuildOpenTypeCff().GetTable("GDEF").ToArray());

        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(22), uint.MaxValue);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", data)));
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(22), 69986);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(70006), 3);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", data)));
    }

    [Fact]
    public void RejectsMalformedOrUnsupportedGdefMarkSets()
    {
        var font = FontEditor.Create(1000, "Gdef Mark Validation", 800, -200).BuildTrueType();
        var data = new byte[22];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010002);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", data[..13])));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 12);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 0);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 2);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GDEF", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 1);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", data)));
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010003);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GDEF", data)));
    }

    [Fact]
    public void ProtectsCaretGlyphsInGdefVersion12()
    {
        var source = FontEditor.Create(1000, "Gdef 1.2 Carets", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var old = CoordinateLigatureCarets();
        var data = new byte[old.Length + 2];
        old.AsSpan(0, 12).CopyTo(data);
        old.AsSpan(12).CopyTo(data.AsSpan(14));
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010002);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 14);
        var editor = FontEditor.From(source.BuildTrueType().WithTable("GDEF", data));

        Assert.Throws<NotSupportedException>(() => editor.SetGlyphMetrics(1, 601, 0));
        Assert.Equal(data, editor.BuildTrueType().GetTable("GDEF").ToArray());
    }

    [Fact]
    public void BoundsGdefMarkSetValidationWorkForRepeatedCoverage()
    {
        const int count = 1000;
        const int sets = 14;
        var coverage = sets + 4 + count * 4;
        var data = new byte[coverage + 4 + count * 2];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010002);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), sets);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(sets), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(sets + 2), count);
        for (var index = 0; index < count; index++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(sets + 4 + index * 4), (uint)(coverage - sets));
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage + 4 + index * 2), (ushort)index);
        }

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage + 2), count);
        var source = FontEditor.Create(1000, "Gdef Mark Work", 800, -200);
        for (var index = 1; index < count; index++)
        {
            source.AddGlyph(new GlyphOutline([]), 600, 0);
        }

        var error = Assert.Throws<NotSupportedException>(() =>
            FontEditor.From(source.BuildTrueType().WithTable("GDEF", data)));
        Assert.Contains("validation work limit", error.Message);
    }

    [Fact]
    public void ProtectsEveryGlyphInGdefCaretCoverageRanges()
    {
        var source = FontEditor.Create(1000, "Gdef Caret Ranges", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var data = new byte[46];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 18);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 26);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(20), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(26), 2);
        for (var offset = 30; offset <= 38; offset += 8)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 2), 4);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 4), 1);
            BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(offset + 6), 50);
        }

        var editor = FontEditor.From(source.BuildTrueType().WithTable("GDEF", data));
        Assert.Throws<NotSupportedException>(() => editor.SetGlyphMetrics(1, 601, 0));
        Assert.Throws<NotSupportedException>(() => editor.SetGlyphMetrics(2, 601, 0));
        Assert.Equal(data, editor.BuildTrueType().GetTable("GDEF").ToArray());
    }

    [Fact]
    public void BoundsGdefCaretValidationWorkForRepeatedOffsets()
    {
        const int glyphCount = 1000;
        const int caretCount = 1000;
        const int list = 12;
        var coverage = list + 4 + glyphCount * 2;
        var ligature = coverage + 10;
        var caret = ligature + 2 + caretCount * 2;
        var data = new byte[caret + 4];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), list);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(list), (ushort)(coverage - list));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(list + 2), glyphCount);
        for (var index = 0; index < glyphCount; index++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(list + 4 + index * 2), (ushort)(ligature - list));
        }

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage + 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage + 4), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage + 6), glyphCount);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(ligature), caretCount);
        for (var index = 0; index < caretCount; index++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(ligature + 2 + index * 2), (ushort)(caret - ligature));
        }

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(caret), 1);
        var source = FontEditor.Create(1000, "Gdef Work", 800, -200);
        for (var index = 0; index < glyphCount; index++)
        {
            source.AddGlyph(new GlyphOutline([]), 600, 0);
        }

        var error = Assert.Throws<NotSupportedException>(() =>
            FontEditor.From(source.BuildTrueType().WithTable("GDEF", data)));
        Assert.Contains("validation work limit", error.Message);
    }

    [Fact]
    public void MutatedGdefCaretsOnlyProduceClassifiedErrors()
    {
        var source = FontEditor.Create(1000, "Gdef Fuzz", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var random = new Random(0x6DEF);
        for (var index = 0; index < 1000; index++)
        {
            var data = CoordinateLigatureCarets();
            for (var change = 0; change < 4; change++)
            {
                data[random.Next(data.Length)] = (byte)random.Next(256);
            }

            var error = Record.Exception(() => FontEditor.From(font.WithTable("GDEF", data)));
            Assert.True(error is null or InvalidDataException or NotSupportedException,
                $"Input {index} produced {error}");
        }
    }

    private static byte[] CoordinateLigatureCarets()
    {
        var gdef = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(gdef, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(8), 12);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(12), 6);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(16), 12);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(18), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(24), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(26), 4);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(28), 1);
        BinaryPrimitives.WriteInt16BigEndian(gdef.AsSpan(30), 50);
        return gdef;
    }

    [Fact]
    public void PreservesEmptyGsubWithNullListsWithoutDroppingIt()
    {
        var source = FontEditor.Create(1000, "Empty Gsub", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var gsub = new byte[10];
        BinaryPrimitives.WriteUInt32BigEndian(gsub, 0x00010000);
        var font = source.BuildTrueType().WithTable("GSUB", gsub);

        var editor = FontEditor.From(font);
        editor.AddGlyph(Box(), 600, 0);
        Assert.Equal(gsub, editor.BuildTrueType().GetTable("GSUB").ToArray());
        Assert.Equal(gsub, editor.BuildOpenTypeCff().GetTable("GSUB").ToArray());
        Assert.Throws<NotSupportedException>(() => editor.RemoveGlyph(1));

        BinaryPrimitives.WriteUInt16BigEndian(gsub.AsSpan(4), 10);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GSUB", gsub)));
    }

    [Fact]
    public void RejectsGdefPointReferencesAndInvalidGlyphClasses()
    {
        var source = FontEditor.Create(1000, "Gdef Validation", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var gdef = new byte[20];
        BinaryPrimitives.WriteUInt32BigEndian(gdef, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(6), 12);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GDEF", gdef)));

        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(6), 0);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(4), 12);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(18), 5);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", gdef)));
    }

    [Fact]
    public void ValidatesGdefClassRangesAndStillRejectsGpos()
    {
        var source = FontEditor.Create(1000, "Gdef Ranges", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var gdef = new byte[22];
        BinaryPrimitives.WriteUInt32BigEndian(gdef, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(10), 12);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(12), 2);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(18), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(20), 255);
        var withGdef = font.WithTable("GDEF", gdef);

        Assert.Equal(gdef, FontEditor.From(withGdef).BuildTrueType().GetTable("GDEF").ToArray());
        var gpos = SimplePairPositioning();
        BinaryPrimitives.WriteUInt16BigEndian(gpos.AsSpan(18), 4);
        var error = Assert.Throws<NotSupportedException>(() =>
            FontEditor.From(withGdef.WithTable("GPOS", gpos)));
        Assert.Contains("GPOS", error.Message);

        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(18), 2);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", gdef)));
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(18), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gdef.AsSpan(20), 256);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", gdef)));
    }

    [Fact]
    public void PreservesStaticGposPairPositioningWithoutChangingGlyphOrder()
    {
        var source = FontEditor.Create(1000, "Gpos Pairs", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var gpos = SimplePairPositioning();
        var editor = FontEditor.From(font.WithTable("GPOS", gpos));

        editor.AddGlyph(Box(), 600, 0);
        Assert.Throws<NotSupportedException>(() => editor.RemoveGlyph(1));
        Assert.Equal(gpos, editor.BuildTrueType().GetTable("GPOS").ToArray());
        Assert.Equal(gpos, editor.BuildOpenTypeCff().GetTable("GPOS").ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreservesGposMarkFilteringWithValidGdefSet(bool extension)
    {
        var source = FontEditor.Create(1000, "Gpos Mark Filter", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var gdef = GdefMarkSets();
        var gpos = MarkFilteredPairPositioning();
        if (extension)
        {
            var extended = new byte[gpos.Length + 8];
            gpos.AsSpan(0, 28).CopyTo(extended);
            gpos.AsSpan(28).CopyTo(extended.AsSpan(36));
            BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(18), 9);
            BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(28), 1);
            BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(30), 2);
            BinaryPrimitives.WriteUInt32BigEndian(extended.AsSpan(32), 8);
            gpos = extended;
        }
        var font = source.BuildTrueType().WithTable("GDEF", gdef).WithTable("GPOS", gpos);
        var editor = FontEditor.From(font);

        editor.AddGlyph(Box(), 600, 0);
        Assert.Throws<NotSupportedException>(() => editor.RemoveGlyph(1));
        foreach (var output in new[] { editor.BuildTrueType(), editor.BuildOpenTypeCff() })
        {
            Assert.Equal(gdef, output.GetTable("GDEF").ToArray());
            Assert.Equal(gpos, output.GetTable("GPOS").ToArray());
        }
    }

    [Fact]
    public void RejectsMissingOrInvalidGposMarkFilteringSets()
    {
        var source = FontEditor.Create(1000, "Gpos Mark Filter Validation", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var gpos = MarkFilteredPairPositioning();
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GPOS", gpos)));
        var emptyGdef = new byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(emptyGdef, 0x00010000);
        Assert.Throws<NotSupportedException>(() =>
            FontEditor.From(font.WithTable("GDEF", emptyGdef).WithTable("GPOS", gpos)));

        var withGdef = font.WithTable("GDEF", GdefMarkSets());
        BinaryPrimitives.WriteUInt16BigEndian(gpos.AsSpan(26), 2);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(withGdef.WithTable("GPOS", gpos)));
        BinaryPrimitives.WriteUInt16BigEndian(gpos.AsSpan(26), 1);
        BinaryPrimitives.WriteUInt16BigEndian(gpos.AsSpan(20), 0x0030);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(withGdef.WithTable("GPOS", gpos)));

        var truncated = new byte[24];
        gpos.AsSpan(0, 24).CopyTo(truncated);
        BinaryPrimitives.WriteUInt16BigEndian(truncated.AsSpan(20), 0x0010);
        BinaryPrimitives.WriteUInt16BigEndian(truncated.AsSpan(22), 0);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(withGdef.WithTable("GPOS", truncated)));
    }

    private static byte[] MarkFilteredPairPositioning()
    {
        var original = SimplePairPositioning();
        var data = new byte[original.Length + 2];
        original.AsSpan(0, 26).CopyTo(data);
        original.AsSpan(26).CopyTo(data.AsSpan(28));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(20), 0x0010);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(26), 1);
        return data;
    }

    private static byte[] GdefMarkSets()
    {
        var data = new byte[48];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010002);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), 24);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 3);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(26), 2);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(28), 12);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(32), 18);
        for (var offset = 36; offset <= 42; offset += 6)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 2), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 4), 1);
        }

        return data;
    }

    [Fact]
    public void RejectsUnsupportedOrMalformedGposPositioning()
    {
        var source = FontEditor.Create(1000, "Gpos Validation", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var gpos = SimplePairPositioning();
        BinaryPrimitives.WriteUInt16BigEndian(gpos.AsSpan(18), 4);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GPOS", gpos)));
        BinaryPrimitives.WriteUInt16BigEndian(gpos.AsSpan(18), 2);
        BinaryPrimitives.WriteUInt16BigEndian(gpos.AsSpan(30), 0x0100);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GPOS", gpos)));
        BinaryPrimitives.WriteUInt16BigEndian(gpos.AsSpan(30), 0x0004);
        BinaryPrimitives.WriteUInt16BigEndian(gpos.AsSpan(46), 2);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", gpos)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PreservesGposSingleDeviceAdjustments(bool array)
    {
        var source = FontEditor.Create(1000, "Gpos Single Devices", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var data = new byte[52];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 4);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(26), (ushort)(array ? 2 : 1));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(30), (ushort)(array ? 0x0044 : 0x0015));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(32), (ushort)(array ? 1 : 7));
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(34), -20);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 18);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(40), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(42), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(44), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(46), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(48), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(50), 0x4000);
        var font = source.BuildTrueType();
        var editor = FontEditor.From(font.WithTable("GPOS", data));

        Assert.Equal(data, editor.BuildTrueType().GetTable("GPOS").ToArray());
        Assert.Equal(data, editor.BuildOpenTypeCff().GetTable("GPOS").ToArray());
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 0);
        Assert.Equal(data, FontEditor.From(font.WithTable("GPOS", data)).BuildTrueType().GetTable("GPOS").ToArray());
    }

    [Fact]
    public void ValidatesGposPairSetRelativeDeviceOffsets()
    {
        var source = FontEditor.Create(1000, "Gpos Pair Devices", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var data = new byte[62];
        SimplePairPositioning().CopyTo(data, 0);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(30), 0x0044);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(32), 0x0080);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(50), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(52), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(54), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(56), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(58), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(60), 0x4000);
        var editor = FontEditor.From(font.WithTable("GPOS", data));
        Assert.Equal(data, editor.BuildTrueType().GetTable("GPOS").ToArray());
        Assert.Equal(data, editor.BuildOpenTypeCff().GetTable("GPOS").ToArray());

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(52), 20);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(52), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(58), 0x8000);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(58), 1);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data[..^1])));
    }

    [Fact]
    public void ValidatesGposClassPairDeviceOffsets()
    {
        var source = FontEditor.Create(1000, "Gpos Class Devices", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var data = new byte[76];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 4);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(26), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), 20);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(30), 0x0010);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(32), 0x0020);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(34), 26);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 34);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(40), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(42), 42);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(44), 42);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(46), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(48), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(50), 1);
        for (var offset = 52; offset <= 60; offset += 8)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 2), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 4), 1);
        }

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(68), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(70), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(72), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(74), 0x1000);
        var editor = FontEditor.From(font.WithTable("GPOS", data));
        Assert.Equal(data, editor.BuildTrueType().GetTable("GPOS").ToArray());
        Assert.Equal(data, editor.BuildOpenTypeCff().GetTable("GPOS").ToArray());
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(44), 60);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
    }

    [Fact]
    public void BoundsGposClassDeviceValidationWork()
    {
        const int classes = 1001;
        const int position = 26;
        var data = new byte[position + 16 + classes * classes * 2];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 4);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position + 2), 38);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position + 4), 0x0010);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position + 8), 46);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position + 10), 54);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position + 12), classes);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position + 14), classes);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(64), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(66), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(68), 1);
        for (var offset = 72; offset <= 80; offset += 8)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 2), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 4), 1);
        }

        var source = FontEditor.Create(1000, "Gpos Device Work", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var error = Assert.Throws<NotSupportedException>(() =>
            FontEditor.From(source.BuildTrueType().WithTable("GPOS", data)));
        Assert.Contains("validation work limit", error.Message);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PreservesGposCoverageContexts(bool chained, bool extension)
    {
        var source = FontEditor.Create(1000, "Gpos Context", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var gpos = CoverageContextPositioning(chained, extension);
        var editor = FontEditor.From(source.BuildTrueType().WithTable("GPOS", gpos));
        editor.AddGlyph(Box(), 600, 0);
        Assert.Throws<NotSupportedException>(() => editor.RemoveGlyph(1));
        Assert.Equal(gpos, editor.BuildTrueType().GetTable("GPOS").ToArray());
        Assert.Equal(gpos, editor.BuildOpenTypeCff().GetTable("GPOS").ToArray());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PreservesGposGlyphContexts(bool chained, bool extension)
    {
        var source = FontEditor.Create(1000, "Gpos Glyph Context", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var gpos = GlyphContextPositioning(chained, extension);
        var editor = FontEditor.From(source.BuildTrueType().WithTable("GPOS", gpos));
        editor.AddGlyph(Box(), 600, 0);
        Assert.Throws<NotSupportedException>(() => editor.RemoveGlyph(1));
        Assert.Equal(gpos, editor.BuildTrueType().GetTable("GPOS").ToArray());
        Assert.Equal(gpos, editor.BuildOpenTypeCff().GetTable("GPOS").ToArray());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PreservesGposClassContexts(bool chained, bool extension)
    {
        var source = FontEditor.Create(1000, "Gpos Class Context", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var gpos = ClassContextPositioning(chained, extension);
        var editor = FontEditor.From(source.BuildTrueType().WithTable("GPOS", gpos));
        editor.AddGlyph(Box(), 600, 0);
        Assert.Throws<NotSupportedException>(() => editor.RemoveGlyph(1));
        Assert.Equal(gpos, editor.BuildTrueType().GetTable("GPOS").ToArray());
        Assert.Equal(gpos, editor.BuildOpenTypeCff().GetTable("GPOS").ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidatesGposClassContextDefinitions(bool chained)
    {
        var source = FontEditor.Create(1000, "Gpos Class Definitions", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var data = ClassContextPositioning(chained, false);
        var definitions = chained ? 3 : 1;
        for (var index = 0; index < definitions; index++)
        {
            var offset = 40 + index * 2;
            var original = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), 0);
            Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), original);
        }

        var definition = 36 + BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(40));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(definition + 2), 3);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(definition + 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(definition), 3);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GPOS", data)));

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(definition), 1);
        var firstInputClass = chained ? 66 : 60;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(firstInputClass), ushort.MaxValue);
        Assert.Equal(data, FontEditor.From(font.WithTable("GPOS", data)).BuildTrueType().GetTable("GPOS").ToArray());

        var ranges = new byte[data.Length + 10];
        data.CopyTo(ranges, 0);
        BinaryPrimitives.WriteUInt16BigEndian(ranges.AsSpan(40), (ushort)(data.Length - 36));
        BinaryPrimitives.WriteUInt16BigEndian(ranges.AsSpan(data.Length), 2);
        BinaryPrimitives.WriteUInt16BigEndian(ranges.AsSpan(data.Length + 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(ranges.AsSpan(data.Length + 4), 1);
        BinaryPrimitives.WriteUInt16BigEndian(ranges.AsSpan(data.Length + 6), 1);
        BinaryPrimitives.WriteUInt16BigEndian(ranges.AsSpan(data.Length + 8), 1);
        Assert.Equal(ranges, FontEditor.From(font.WithTable("GPOS", ranges)).BuildTrueType().GetTable("GPOS").ToArray());
    }

    private static byte[] ClassContextPositioning(bool chained, bool extension)
    {
        var original = GlyphContextPositioning(chained, false);
        var definitionCount = chained ? 3 : 1;
        var inserted = definitionCount * 2;
        var definitions = original.Length + inserted;
        var data = new byte[definitions + definitionCount * 8];
        original.AsSpan(0, 40).CopyTo(data);
        original.AsSpan(40).CopyTo(data.AsSpan(40 + inserted));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), (ushort)(8 + inserted));
        var singleOffset = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(34));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(34), (ushort)(singleOffset + inserted));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(42 + inserted), (ushort)(14 + inserted));
        for (var index = 0; index < definitionCount; index++)
        {
            var definition = definitions + index * 8;
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(40 + index * 2), (ushort)(definition - 36));
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(definition), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(definition + 2), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(definition + 4), 1);
        }

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan((chained ? 60 : 58) + inserted), 0);
        if (chained)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(56 + inserted), 0);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(64 + inserted), 0);
        }

        if (!extension)
        {
            return data;
        }

        var extended = new byte[data.Length + 8];
        data.AsSpan(0, 36).CopyTo(extended);
        data.AsSpan(36).CopyTo(extended.AsSpan(44));
        BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(20), 9);
        BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(34), (ushort)(singleOffset + inserted + 8));
        BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(36), 1);
        BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(38), (ushort)(chained ? 8 : 7));
        BinaryPrimitives.WriteUInt32BigEndian(extended.AsSpan(40), 8);
        return extended;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidatesGposGlyphContextRules(bool chained)
    {
        var source = FontEditor.Create(1000, "Gpos Glyph Rules", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var data = GlyphContextPositioning(chained, false);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(42), 0);
        Assert.Equal(data, FontEditor.From(font.WithTable("GPOS", data)).BuildTrueType().GetTable("GPOS").ToArray());
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(42), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(46), 0);
        Assert.Equal(data, FontEditor.From(font.WithTable("GPOS", data)).BuildTrueType().GetTable("GPOS").ToArray());
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(46), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(52), 0);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(52), 4);
        var inputCount = chained ? 58 : 54;
        var inputGlyph = chained ? 60 : 58;
        var sequenceIndex = chained ? 68 : 60;
        var lookupIndex = chained ? 70 : 62;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(inputCount), 0);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(inputCount), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(inputGlyph), 3);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(inputGlyph), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(sequenceIndex), 2);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(sequenceIndex), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(lookupIndex), 2);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        if (chained)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(lookupIndex), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(56), 3);
            Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(56), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(64), 3);
            Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        }
    }

    [Fact]
    public void BoundsGposGlyphContextValidationWork()
    {
        const int count = 1000;
        const int position = 26;
        var coverage = position + 6 + count * 2;
        var set = coverage + 10;
        var rule = set + 2 + count * 2;
        var data = new byte[rule + 4];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 4);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 7);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position + 2), (ushort)(coverage - position));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position + 4), count);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage + 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(set), count);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(rule), 1);
        for (var index = 0; index < count; index++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position + 6 + index * 2), (ushort)(set - position));
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(set + 2 + index * 2), (ushort)(rule - set));
        }

        var source = FontEditor.Create(1000, "Gpos Glyph Work", 800, -200);
        var error = Assert.Throws<NotSupportedException>(() =>
            FontEditor.From(source.BuildTrueType().WithTable("GPOS", data)));
        Assert.Contains("validation work limit", error.Message);
    }

    private static byte[] GlyphContextPositioning(bool chained, bool extension)
    {
        var single = chained ? 72 : 64;
        var data = new byte[single + 14];
        CoverageContextPositioning(false, false).AsSpan(0, 36).CopyTo(data);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(20), (ushort)(chained ? 8 : 7));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(34), (ushort)(single - 28));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(40), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(42), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(44), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(46), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(48), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(50), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(52), 4);
        if (chained)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(54), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(56), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(58), 2);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(60), 2);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(62), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(64), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(66), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(68), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(70), 1);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(54), 2);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(56), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(58), 2);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(60), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(62), 1);
        }

        CoverageContextPositioning(false, false).AsSpan(62).CopyTo(data.AsSpan(single));
        if (!extension)
        {
            return data;
        }

        var extended = new byte[data.Length + 8];
        data.AsSpan(0, 36).CopyTo(extended);
        data.AsSpan(36).CopyTo(extended.AsSpan(44));
        BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(20), 9);
        BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(34), (ushort)(single + 8 - 28));
        BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(36), 1);
        BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(38), (ushort)(chained ? 8 : 7));
        BinaryPrimitives.WriteUInt32BigEndian(extended.AsSpan(40), 8);
        return extended;
    }

    [Fact]
    public void RejectsInvalidGposContextReferences()
    {
        var source = FontEditor.Create(1000, "Gpos Context Validation", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var data = CoverageContextPositioning(false, false);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(42), 0);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(42), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(46), 2);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(46), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(48), 2);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(48), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), 7);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 4);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 3);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), 0);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));

        var chained = CoverageContextPositioning(true, false);
        BinaryPrimitives.WriteUInt16BigEndian(chained.AsSpan(40), 0);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", chained)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void PreservesGposContextsInvokingPositioningExtensions(int nestedType)
    {
        var source = FontEditor.Create(1000, "Gpos Context Extension", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var original = CoverageContextPositioning(false, false);
        var nested = nestedType == 1 ? original[62..] : SimplePairPositioning()[26..];
        var data = new byte[70 + nested.Length];
        original.AsSpan(0, 62).CopyTo(data);
        nested.CopyTo(data, 70);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), 9);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(62), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(64), (ushort)nestedType);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(66), 8);
        var font = source.BuildTrueType();
        var editor = FontEditor.From(font.WithTable("GPOS", data));
        Assert.Equal(data, editor.BuildTrueType().GetTable("GPOS").ToArray());
        Assert.Equal(data, editor.BuildOpenTypeCff().GetTable("GPOS").ToArray());

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(64), 7);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GPOS", data)));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(64), (ushort)nestedType);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(34), 0);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", data)));
    }

    [Fact]
    public void BoundsRepeatedGposContextExtensionValidation()
    {
        const int count = 1000;
        const int lookup = 28;
        var context = lookup + 6 + count * 2;
        var coverage = context + 8 + count * 4;
        var extension = coverage + 6;
        var single = extension + 8;
        var data = new byte[single + 14];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 6);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(20), 7);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(26), (ushort)(context - 20));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(lookup), 9);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(lookup + 4), count);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(context), 3);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(context + 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(context + 4), count);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(context + 6), (ushort)(coverage - context));
        for (var index = 0; index < count; index++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(lookup + 6 + index * 2), (ushort)(extension - lookup));
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(context + 8 + index * 4 + 2), 1);
        }

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage + 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage + 4), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(extension), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(extension + 2), 1);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(extension + 4), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(single), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(single + 2), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(single + 8), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(single + 10), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(single + 12), 1);
        var source = FontEditor.Create(1000, "Gpos Context Extension Work", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var error = Assert.Throws<NotSupportedException>(() =>
            FontEditor.From(source.BuildTrueType().WithTable("GPOS", data)));
        Assert.Contains("validation work limit", error.Message);
    }

    [Fact]
    public void BoundsGposContextCoverageValidationWork()
    {
        const int count = 1000;
        const int position = 26;
        var coverage = position + 6 + count * 2;
        var data = new byte[coverage + 4 + count * 2];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 4);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 7);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position), 3);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position + 2), count);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage + 2), count);
        for (var index = 0; index < count; index++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(position + 6 + index * 2), (ushort)(coverage - position));
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(coverage + 4 + index * 2), (ushort)index);
        }

        var source = FontEditor.Create(1000, "Gpos Context Work", 800, -200);
        for (var index = 1; index < count; index++)
        {
            source.AddGlyph(new GlyphOutline([]), 600, 0);
        }

        var error = Assert.Throws<NotSupportedException>(() =>
            FontEditor.From(source.BuildTrueType().WithTable("GPOS", data)));
        Assert.Contains("validation work limit", error.Message);
    }

    [Fact]
    public void MutatedGposContextsOnlyProduceClassifiedErrors()
    {
        var source = FontEditor.Create(1000, "Gpos Context Fuzz", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var random = new Random(0x687);
        for (var index = 0; index < 1500; index++)
        {
            var chained = index % 2 == 0;
            var extension = index % 4 < 2;
            var data = (index % 3) switch
            {
                0 => CoverageContextPositioning(chained, extension),
                1 => GlyphContextPositioning(chained, extension),
                _ => ClassContextPositioning(chained, extension)
            };
            for (var change = 0; change < 4; change++)
            {
                data[random.Next(data.Length)] = (byte)random.Next(256);
            }

            var error = Record.Exception(() => FontEditor.From(font.WithTable("GPOS", data)));
            Assert.True(error is null or InvalidDataException or NotSupportedException,
                $"Input {index} produced {error}");
        }
    }

    private static byte[] CoverageContextPositioning(bool chained, bool extension)
    {
        var single = chained ? 82 : 62;
        var data = new byte[single + 14];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 6);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(20), (ushort)(chained ? 8 : 7));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(26), 16);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(32), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(34), (ushort)(single - 28));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 3);
        var coverage = chained ? 58 : 50;
        if (chained)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(40), 22);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(42), 2);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(44), 28);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(46), 34);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(48), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(50), 40);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(52), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(54), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(56), 1);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), 2);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(40), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(42), 14);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(44), 20);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(46), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(48), 1);
        }

        for (var offset = coverage; offset < single; offset += 6)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 2), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 4), 1);
        }

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(single), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(single + 2), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(single + 4), 4);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(single + 6), -40);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(single + 8), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(single + 10), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(single + 12), 1);
        if (!extension)
        {
            return data;
        }

        var extended = new byte[data.Length + 8];
        data.AsSpan(0, 36).CopyTo(extended);
        data.AsSpan(36).CopyTo(extended.AsSpan(44));
        BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(20), 9);
        BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(34), (ushort)(single + 8 - 28));
        BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(36), 1);
        BinaryPrimitives.WriteUInt16BigEndian(extended.AsSpan(38), (ushort)(chained ? 8 : 7));
        BinaryPrimitives.WriteUInt32BigEndian(extended.AsSpan(40), 8);
        return extended;
    }

    [Fact]
    public void PreservesGposExtensionSinglePositioningAndRangeCoverage()
    {
        var source = FontEditor.Create(1000, "Gpos Single", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var data = new byte[56];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 4);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 9);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(26), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), 1);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(30), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(34), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), 4);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(40), 2);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(42), -20);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(44), -30);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(46), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(48), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(50), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(52), 2);
        var font = source.BuildTrueType().WithTable("GPOS", data);

        Assert.Equal(data, FontEditor.From(font).BuildTrueType().GetTable("GPOS").ToArray());
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(54), 1);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(source.BuildTrueType().WithTable("GPOS", data)));
    }

    [Fact]
    public void PreservesGposPairClassPositioning()
    {
        var source = FontEditor.Create(1000, "Gpos Classes", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var data = new byte[76];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 4);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(26), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), 24);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(30), 4);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(34), 30);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 38);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(40), 2);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(48), -40);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(50), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(52), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(54), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(56), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(58), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(60), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(62), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(64), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(66), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(68), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(70), 1);
        var font = source.BuildTrueType().WithTable("GPOS", data);

        Assert.Equal(data, FontEditor.From(font).BuildTrueType().GetTable("GPOS").ToArray());
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(62), 2);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(source.BuildTrueType().WithTable("GPOS", data)));
    }

    [Fact]
    public void BoundsGposValidationWorkForRepeatedLookups()
    {
        const int lookupCount = 1001;
        const int subtableCount = 1000;
        const int list = 14;
        var lookup = list + 2 + lookupCount * 2;
        var subtable = lookup + 6 + subtableCount * 2;
        var data = new byte[subtable + 14];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), list);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(list), lookupCount);
        for (var index = 0; index < lookupCount; index++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(list + 2 + index * 2), (ushort)(lookup - list));
        }

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(lookup), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(lookup + 4), subtableCount);
        for (var index = 0; index < subtableCount; index++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(lookup + 6 + index * 2), (ushort)(subtable - lookup));
        }

        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(subtable), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(subtable + 2), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(subtable + 8), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(subtable + 10), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(subtable + 12), 1);
        var source = FontEditor.Create(1000, "Gpos Work", 800, -200);
        source.AddGlyph(Box(), 600, 0);

        var error = Assert.Throws<NotSupportedException>(() =>
            FontEditor.From(source.BuildTrueType().WithTable("GPOS", data)));
        Assert.Contains("validation work limit", error.Message);
    }

    [Fact]
    public void MutatedGposOnlyProducesClassifiedErrors()
    {
        var source = FontEditor.Create(1000, "Gpos Fuzz", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var random = new Random(0x6705);
        for (var index = 0; index < 1000; index++)
        {
            var data = SimplePairPositioning();
            for (var change = 0; change < 4; change++)
            {
                data[random.Next(data.Length)] = (byte)random.Next(256);
            }

            var error = Record.Exception(() => FontEditor.From(font.WithTable("GPOS", data)));
            Assert.True(error is null or InvalidDataException or NotSupportedException,
                $"Input {index} produced {error}");
        }
    }

    private static byte[] SimplePairPositioning()
    {
        var data = new byte[50];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 14);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(16), 4);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 2);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), 8);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(26), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), 12);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(30), 4);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(34), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(36), 18);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(38), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(40), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(42), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(44), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(46), 1);
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(48), -40);
        return data;
    }

    [Fact]
    public void ImportsCffUsingOneTableSnapshot()
    {
        var source = FontEditor.Create(1000, "Snapshot", 800, -200).BuildOpenTypeCff();
        var original = source.GetTable("CFF ");
        var padded = new byte[original.Length + 2 * 1024 * 1024];
        original.Span.CopyTo(padded);
        var font = source.WithTable("CFF ", padded);
        _ = FontEditor.From(font);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var editor = FontEditor.From(font);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(1, editor.GlyphCount);
        Assert.True(allocated < padded.Length + 512 * 1024,
            $"Import allocated {allocated} bytes for a {padded.Length}-byte CFF table.");
    }

    [Fact]
    public void RebuildsLinearThresholdsForUnhintedTrueTypeEdits()
    {
        var source = FontEditor.Create(1000, "LTSH", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(new GlyphOutline([]), 400, 0);
        var font = WithLinearThresholds(source.BuildTrueType(), [1, 25, 50]);

        var editor = FontEditor.From(font);
        editor.RemoveGlyph(1);
        var added = editor.AddGlyph(Box(), 700, 0);
        editor.MapCharacter('A', added);
        editor.SetGlyphMetrics(1, 500, 0);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());
        var ltsh = generated.GetTable("LTSH").ToArray();

        Assert.Equal(new byte[] { 0, 0, 0, 3, 1, 1, 1 }, ltsh);
        Assert.Equal((ushort)3, FontMetrics.Read(generated).GlyphCount);
        Assert.Equal("gid00002_1", FontInfo.Read(generated).Glyphs[added].Name);
        Assert.Equal((ushort)added, CharacterMap.Read(generated).Mappings['A']);
        Assert.True((BinaryPrimitives.ReadUInt16BigEndian(generated.GetTable("head").Span[16..]) & 0x10) != 0);
        Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCff());
    }

    [Fact]
    public void RejectsUnsupportedOrMalformedLinearThresholds()
    {
        var source = FontEditor.Create(1000, "LTSH Validation", 800, -200).BuildTrueType();
        var valid = WithLinearThresholds(source, [1]);

        Assert.Throws<InvalidDataException>(() => FontEditor.From(valid.WithTable("LTSH", new byte[] { 0, 0, 0 })));
        Assert.Throws<InvalidDataException>(() => FontEditor.From(valid.WithTable("LTSH", new byte[] { 0, 0, 0, 2, 1 })));
        Assert.Throws<NotSupportedException>(() => FontEditor.From(valid.WithTable("LTSH", new byte[] { 0, 1, 0, 1, 1 })));
        Assert.Throws<NotSupportedException>(() => FontEditor.From(valid.WithTable("LTSH", new byte[] { 0, 0, 0, 1, 1, 0 })));
        Assert.Throws<NotSupportedException>(() => FontEditor.From(source.WithTable("LTSH", new byte[] { 0, 0, 0, 1, 1 })));
        foreach (var tag in new[] { "cvt ", "fpgm", "prep" })
        {
            var error = Assert.Throws<NotSupportedException>(() => FontEditor.From(valid.WithTable(tag, new byte[] { 0 })));
            Assert.Contains(tag, error.Message);
        }
    }

    [Fact]
    public void RejectsLinearThresholdFontsWithGlyphInstructions()
    {
        var source = FontEditor.Create(1000, "LTSH Hints", 800, -200).BuildTrueType();
        var glyf = new byte[16];
        BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(10), 1);
        glyf[12] = 0x18;
        var loca = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(4), 16);
        var font = WithLinearThresholds(source.WithTable("glyf", glyf).WithTable("loca", loca), [1]);

        var error = Assert.Throws<NotSupportedException>(() => FontEditor.From(font));
        Assert.Contains("hint instructions", error.Message);
        var dropping = font.WithTable("prep", new byte[] { 0 });
        Assert.Throws<NotSupportedException>(() => FontEditor.FromWithTablePolicy(dropping, FontEditorTablePolicy.Preserve));
        var editor = FontEditor.FromWithTablePolicy(dropping, FontEditorTablePolicy.Drop);
        Assert.True(editor.HintingRemoved);
        Assert.Contains("LTSH", editor.DroppedTables);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());

        Assert.False(generated.TryGetTable("LTSH", out _));
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16BigEndian(generated.GetTable("head").Span[16..]) & 0x0010);
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16BigEndian(generated.GetTable("maxp").Span[24..]));
    }

    [Fact]
    public void KeepsLinearThresholdsWhenDropImportsUnhintedTrueType()
    {
        var source = FontEditor.Create(1000, "Drop Unhinted", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = WithLinearThresholds(source.BuildTrueType(), [1, 25]);

        var editor = FontEditor.FromWithTablePolicy(font, FontEditorTablePolicy.Drop);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());

        Assert.False(editor.HintingRemoved);
        Assert.DoesNotContain("LTSH", editor.DroppedTables);
        Assert.Equal(new byte[] { 0, 0, 0, 2, 1, 1 }, generated.GetTable("LTSH").ToArray());
        Assert.Equal((ushort)0x0010, BinaryPrimitives.ReadUInt16BigEndian(generated.GetTable("head").Span[16..]) & 0x0010);
    }

    [Fact]
    public void PreservesDegenerateSinglePointContours()
    {
        var source = FontEditor.Create(1000, "Degenerate Contour", 800, -200).BuildTrueType();
        var glyf = new byte[17];
        BinaryPrimitives.WriteInt16BigEndian(glyf, 1);
        for (var index = 0; index < 4; index++)
        {
            BinaryPrimitives.WriteInt16BigEndian(glyf.AsSpan(2 + index * 2), 100);
        }

        BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(10), 0);
        glyf[14] = 0x37;
        glyf[15] = 100;
        glyf[16] = 100;
        var loca = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(4), 17);
        var font = source.WithTable("glyf", glyf).WithTable("loca", loca);

        var contour = Assert.Single(new TrueTypeGlyphReader(font).ReadGlyph(0).Contours);
        Assert.Empty(contour.Segments);
        Assert.Equal(100, contour.Start.X);
        Assert.Equal(100, contour.Start.Y);

        var generated = FontEditor.From(font).BuildTrueType();
        var reread = Assert.Single(new TrueTypeGlyphReader(generated).ReadGlyph(0).Contours);
        Assert.Empty(reread.Segments);
        Assert.Equal(100, reread.Start.X);
    }

    [Fact]
    public void ReportsHintingOnlyForNonEmptyCompositeInstructionBlocks()
    {
        Assert.Throws<NotSupportedException>(() => FontEditor.From(CompositeWithInstructions(3)));
        Assert.True(FontEditor.FromWithTablePolicy(CompositeWithInstructions(3), FontEditorTablePolicy.Drop).HintingRemoved);

        Assert.False(FontEditor.From(CompositeWithInstructions(0)).HintingRemoved);
    }

    [Fact]
    public void RemovesInstructionsFromPreservedCompositeAndItsSimpleComponent()
    {
        var source = CompositeWithInstructions(3);
        var originalGlyf = source.GetTable("glyf").ToArray();
        var glyf = new byte[originalGlyf.Length + 2];
        originalGlyf.AsSpan(0, 14).CopyTo(glyf);
        BinaryPrimitives.WriteUInt16BigEndian(glyf.AsSpan(12), 2);
        glyf[14] = 0x4B;
        glyf[15] = 0x21;
        originalGlyf.AsSpan(14).CopyTo(glyf.AsSpan(16));
        var loca = source.GetTable("loca").ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(8), 17);
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(12), (uint)glyf.Length);
        source = source.WithTable("glyf", glyf).WithTable("loca", loca);

        var editor = FontEditor.FromWithTablePolicy(source, FontEditorTablePolicy.Drop);
        var output = SfntFont.Read(editor.BuildTrueType().ToArray());
        var outputLoca = output.GetTable("loca").Span;
        var outputGlyf = output.GetTable("glyf").Span;
        var simpleOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(outputLoca[4..]);
        var compositeOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(outputLoca[8..]);
        var compositeEnd = (int)BinaryPrimitives.ReadUInt32BigEndian(outputLoca[12..]);
        var composite = outputGlyf[compositeOffset..compositeEnd];
        Assert.True(editor.HintingRemoved);
        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(outputGlyf[(simpleOffset + 12)..]));
        Assert.Equal(-1, BinaryPrimitives.ReadInt16BigEndian(composite));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(composite[10..]) & 0x0100);
        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(composite[16..]) & 0x0100);
        Assert.True(composite[22..].IndexOfAnyExcept((byte)0) < 0);
        Assert.Equal(2, new TrueTypeGlyphReader(output).ReadGlyph(2).Contours.Count);
    }

    [Fact]
    public void LonePointContourStillEnforcesPointLimit()
    {
        var editor = FontEditor.Create(1000, "Point Limit", 800, -200);
        var segments = Enumerable.Range(0, ushort.MaxValue)
            .Select(_ => (OutlineSegment)new LineSegment(new FontPoint(0, 0)))
            .ToList();
        editor.AddGlyph(
            new GlyphOutline([
                new GlyphContour(new FontPoint(0, 0), segments),
                new GlyphContour(new FontPoint(5, 5), [])
            ]),
            600, 0);

        var error = Assert.Throws<InvalidOperationException>(() => editor.BuildTrueType());
        Assert.Contains("point limit", error.Message);
    }

    [Fact]
    public void RejectsOversizedTrueTypeGlyphBeforeAllocatingAllPoints()
    {
        var editor = FontEditor.Create(1000, "Point Budget", 800, -200);
        var segments = Enumerable.Repeat<OutlineSegment>(new LineSegment(new FontPoint(1, 0)), 1_000_000);
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var error = Assert.Throws<InvalidOperationException>(() => editor.BuildTrueType());
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Contains("point limit", error.Message);
        Assert.True(allocated < 3 * 1024 * 1024, $"Rejection allocated {allocated} bytes.");
    }

    [Fact]
    public void RejectsOutOfRangeCubicBeforeAllocatingAllConvertedSegments()
    {
        var editor = FontEditor.Create(1000, "Cubic Budget", 800, -200);
        var curve = new CubicSegment(
            new FontPoint(100_000_000_000_000, 0), new FontPoint(-100_000_000_000_000, 0),
            new FontPoint(0, 0));
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), [curve])]), 600, 0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var error = Assert.Throws<InvalidOperationException>(editor.BuildTrueType);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Contains("coordinate", error.Message);
        Assert.True(allocated < 2 * 1024 * 1024, $"Rejection allocated {allocated} bytes.");
    }

    [Theory]
    [InlineData(65534, true)]
    [InlineData(65535, false)]
    public void EnforcesTrueTypePointLimitAtTheBoundary(int segmentCount, bool supported)
    {
        var editor = FontEditor.Create(1000, "Point Boundary", 800, -200);
        var segments = Enumerable.Repeat<OutlineSegment>(new LineSegment(new FontPoint(1, 0)), segmentCount);
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        if (supported)
        {
            Assert.Equal(2, FontMetrics.Read(editor.BuildTrueType()).GlyphCount);
        }
        else
        {
            Assert.Contains("point limit", Assert.Throws<InvalidOperationException>(editor.BuildTrueType).Message);
        }
    }

    [Fact]
    public void BuildsLargeTrueTypeGlyphWithoutCopyingEncodedPointArrays()
    {
        var editor = FontEditor.Create(1000, "Point Copy Budget", 800, -200);
        var segments = Enumerable.Repeat<OutlineSegment>(new LineSegment(new FontPoint(1, 0)), 65_534);
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var font = editor.BuildTrueType();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(2, FontMetrics.Read(font).GlyphCount);
        Assert.Equal(ushort.MaxValue, BinaryPrimitives.ReadUInt16BigEndian(font.GetTable("maxp").Span[6..]));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(font.GetTable("maxp").Span[8..]));
        Assert.True(allocated < 5 * 1024 * 1024 / 2, $"TrueType generation allocated {allocated} bytes.");
    }

    [Theory]
    [InlineData(32767, true)]
    [InlineData(32768, false)]
    public void EnforcesTrueTypeContourLimitAtTheBoundary(int contourCount, bool supported)
    {
        var editor = FontEditor.Create(1000, "Contour Boundary", 800, -200);
        var contour = new GlyphContour(new FontPoint(0, 0), []);
        editor.AddGlyph(new GlyphOutline(Enumerable.Repeat(contour, contourCount)), 600, 0);

        if (supported)
        {
            Assert.Equal(2, FontMetrics.Read(editor.BuildTrueType()).GlyphCount);
        }
        else
        {
            Assert.Contains("contour limit", Assert.Throws<InvalidOperationException>(editor.BuildTrueType).Message);
        }
    }

    [Fact]
    public void BuildsLargeCffWithoutAllocatingTrueTypePointArray()
    {
        var editor = FontEditor.Create(1000, "Cff Point Budget", 800, -200);
        var segments = Enumerable.Repeat<OutlineSegment>(new LineSegment(new FontPoint(1, 0)), 1_000_000);
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var cff = editor.BuildOpenTypeCff();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(GlyphOutlineKind.Cff, cff.OutlineKind);
        Assert.True(allocated < 32 * 1024 * 1024, $"CFF generation allocated {allocated} bytes.");
    }

    [Fact]
    public void LimitsAggregateGenerationWorkWithoutChangingUnboundedOutput()
    {
        var editor = FontEditor.Create(1000, "Generation Budget", 800, -200);
        var contour = new GlyphContour(new FontPoint(0, 0), [
            new LineSegment(new FontPoint(100, 0)),
            new LineSegment(new FontPoint(100, 100)),
            new LineSegment(new FontPoint(0, 0))
        ]);
        editor.AddGlyph(new GlyphOutline([contour]), 600, 0);

        Assert.Throws<ArgumentOutOfRangeException>(() => editor.BuildTrueTypeWithWorkLimit(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.BuildOpenTypeCffWithWorkLimit(-1));
        Assert.Throws<NotSupportedException>(() => editor.BuildTrueTypeWithWorkLimit(5));
        Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCffWithWorkLimit(5));
        Assert.Equal(editor.BuildTrueType().ToArray(), editor.BuildTrueTypeWithWorkLimit(6).ToArray());
        Assert.Equal(editor.BuildOpenTypeCff().ToArray(), editor.BuildOpenTypeCffWithWorkLimit(6).ToArray());
    }

    [Fact]
    public void GenerationWorkIncludesConvertedQuadratics()
    {
        var editor = FontEditor.Create(1000, "Cubic Generation Budget", 800, -200);
        var contour = new GlyphContour(new FontPoint(0, 0), [
            new CubicSegment(new FontPoint(1, 0), new FontPoint(2, 0), new FontPoint(3, 0))
        ]);
        editor.AddGlyph(new GlyphOutline([contour]), 600, 0);

        Assert.Throws<NotSupportedException>(() => editor.BuildTrueTypeWithWorkLimit(4));
        Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCffWithWorkLimit(4));
        Assert.Equal(editor.BuildTrueType().ToArray(), editor.BuildTrueTypeWithWorkLimit(5).ToArray());
        Assert.Equal(editor.BuildOpenTypeCff().ToArray(), editor.BuildOpenTypeCffWithWorkLimit(5).ToArray());
    }

    [Fact]
    public void GenerationWorkRejectsLargeOutlinesBeforeEncoding()
    {
        var editor = FontEditor.Create(1000, "Generation Limit", 800, -200);
        var segments = Enumerable.Repeat<OutlineSegment>(new LineSegment(new FontPoint(1, 0)), 1_000_000);
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<NotSupportedException>(() => editor.BuildTrueTypeWithWorkLimit(100));
        Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCffWithWorkLimit(100));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 256 * 1024, $"Rejection allocated {allocated} bytes.");
    }

    [Fact]
    public void GenerationWorkDoesNotChargeUnusedCffSourceConversion()
    {
        var editor = FontEditor.Create(1000, "Cff Source Budget", 800, -200);
        editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new CubicSegment(new FontPoint(1, 0), new FontPoint(2, 0), new FontPoint(3, 0))
            ])
        ]), 600, 0);
        var source = editor.BuildOpenTypeCff();
        var sourceOutline = new CffGlyphReader(source).ReadGlyph(1);
        var budget = 2L + sourceOutline.Contours.Count +
            sourceOutline.Contours.Sum(contour => contour.Segments.Count);
        var imported = FontEditor.From(source);

        Assert.Equal(imported.BuildOpenTypeCff().ToArray(), imported.BuildOpenTypeCffWithWorkLimit(budget).ToArray());
    }

    [Fact]
    public void CffCoordinatesDoNotAccumulateRelativeRoundingError()
    {
        const int segmentCount = 10_000;
        var editor = FontEditor.Create(1000, "Cff Precision", 800, -200);
        var segments = Enumerable.Range(1, segmentCount)
            .Select(index => new LineSegment(new FontPoint(index * 0.00001, -index * 0.00001)));
        var glyph = editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        var outline = new CffGlyphReader(editor.BuildOpenTypeCff()).ReadGlyph(glyph);
        var end = Assert.Single(outline.Contours).Segments[segmentCount - 1].End;
        Assert.True(Math.Abs(end.X - 0.1) <= 1.0 / 65536, $"X coordinate drifted to {end.X}.");
        Assert.True(Math.Abs(end.Y + 0.1) <= 1.0 / 65536, $"Y coordinate drifted to {end.Y}.");
    }

    [Fact]
    public void CffQuantizesCurveControlsAndSubsequentContourPositions()
    {
        var editor = FontEditor.Create(1000, "Cff Curves", 800, -200);
        var start = new FontPoint(0.00001, -0.00001);
        var control1 = new FontPoint(0.123456, -0.123456);
        var control2 = new FontPoint(0.234567, -0.234567);
        var end = new FontPoint(0.345678, -0.345678);
        var quadraticControl = new FontPoint(0.456789, -0.456789);
        var quadraticEnd = new FontPoint(0.567891, -0.567891);
        var nextStart = new FontPoint(0.678912, -0.678912);
        var glyph = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new LineSegment(start),
                new CubicSegment(control1, control2, end),
                new QuadraticSegment(quadraticControl, quadraticEnd)
            ]),
            new GlyphContour(nextStart, [new LineSegment(new FontPoint(0.789123, -0.789123))])
        ]), 600, 0);

        var contours = new CffGlyphReader(editor.BuildOpenTypeCff()).ReadGlyph(glyph).Contours;
        var cubic = Assert.IsType<CubicSegment>(contours[0].Segments[1]);
        var quadratic = Assert.IsType<CubicSegment>(contours[0].Segments[2]);
        AssertPointNear(control1, cubic.Control1);
        AssertPointNear(control2, cubic.Control2);
        AssertPointNear(end, cubic.End);
        AssertPointNear(new FontPoint(
            end.X + 2 * (quadraticControl.X - end.X) / 3,
            end.Y + 2 * (quadraticControl.Y - end.Y) / 3), quadratic.Control1);
        AssertPointNear(new FontPoint(
            quadraticEnd.X + 2 * (quadraticControl.X - quadraticEnd.X) / 3,
            quadraticEnd.Y + 2 * (quadraticControl.Y - quadraticEnd.Y) / 3), quadratic.Control2);
        AssertPointNear(quadraticEnd, quadratic.End);
        AssertPointNear(nextStart, contours[1].Start);

        static void AssertPointNear(FontPoint expected, FontPoint actual)
        {
            Assert.True(Math.Abs(expected.X - actual.X) <= 1.0 / 65536);
            Assert.True(Math.Abs(expected.Y - actual.Y) <= 1.0 / 65536);
        }
    }

    [Theory]
    [InlineData(-32768.000001, true)]
    [InlineData(-32768.00002, false)]
    public void CffChecksQuantizedCoordinateDeltasAgainstType2Range(double endX, bool supported)
    {
        var editor = FontEditor.Create(1000, "Cff Range", 800, -200);
        var glyph = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new LineSegment(new FontPoint(0.000007, 0)),
                new LineSegment(new FontPoint(endX, 0))
            ])
        ]), 600, short.MinValue);

        if (supported)
        {
            var outline = new CffGlyphReader(editor.BuildOpenTypeCff()).ReadGlyph(glyph);
            Assert.Equal(-32768, Assert.Single(outline.Contours).Segments[1].End.X);
        }
        else
        {
            Assert.Contains("16.16 range",
                Assert.Throws<InvalidOperationException>(editor.BuildOpenTypeCff).Message);
        }
    }

    private static SfntFont CompositeWithInstructions(ushort instructionLength)
    {
        var source = FontEditor.Create(1000, "Composite Hints", 800, -200);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        var font = source.BuildTrueType();
        var simple = new byte[15];
        BinaryPrimitives.WriteInt16BigEndian(simple, 1);
        BinaryPrimitives.WriteUInt16BigEndian(simple.AsSpan(10), 0);
        simple[14] = 0x31;

        // glyph 2 是复合字形：首个组件声明 WE_HAVE_INSTRUCTIONS，末个组件不声明。
        var composite = new byte[10 + 6 + 6 + 2 + instructionLength];
        BinaryPrimitives.WriteInt16BigEndian(composite, -1);
        var position = 10;
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(position), 0x0122);
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(position + 2), 1);
        position += 6;
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(position), 0x0002);
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(position + 2), 1);
        position += 6;
        BinaryPrimitives.WriteUInt16BigEndian(composite.AsSpan(position), instructionLength);
        if (instructionLength > 0)
        {
            composite[position + 2] = 0x4B;
        }

        var glyf = new byte[simple.Length + composite.Length];
        simple.CopyTo(glyf, 0);
        composite.CopyTo(glyf, simple.Length);
        var loca = new byte[16];
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(4), 0);
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(8), (uint)simple.Length);
        BinaryPrimitives.WriteUInt32BigEndian(loca.AsSpan(12), (uint)glyf.Length);
        return font.WithTable("glyf", glyf).WithTable("loca", loca);
    }

    [Fact]
    public void DropsOnlyExplicitlySelectedOptionalTablesAndReportsThem()
    {
        var source = FontEditor.Create(1000, "Lossy Tables", 800, -200).BuildTrueType();
        var tags = new[] { "VDMX", "hdmx", "EBDT", "EBLC", "meta", "cvt ", "fpgm", "prep", "DSIG" };
        foreach (var tag in tags)
        {
            source = source.WithTable(tag, new byte[] { 0 });
        }

        Assert.Throws<NotSupportedException>(() => FontEditor.From(source));
        Assert.Throws<NotSupportedException>(() => FontEditor.FromWithTablePolicy(source, FontEditorTablePolicy.Preserve));
        var editor = FontEditor.From(source, 100, 4096, 100, FontEditorTablePolicy.Drop);
        Assert.Equal(tags.Order(), editor.DroppedTables.Order());
        foreach (var output in new[] { editor.BuildTrueType(), editor.BuildOpenTypeCff() })
        {
            var reopened = SfntFont.Read(output.ToArray());
            Assert.All(editor.DroppedTables, tag => Assert.False(reopened.TryGetTable(tag, out _)));
        }
        Assert.Throws<InvalidDataException>(() =>
            FontEditor.FromWithTablePolicy(source.WithTable("GPOS", new byte[] { 0 }), FontEditorTablePolicy.Drop));
        Assert.Throws<ArgumentOutOfRangeException>(() => FontEditor.FromWithTablePolicy(source, (FontEditorTablePolicy)99));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)editor.DroppedTables).Add("GPOS"));
    }

    [Fact]
    public void PreservesSupportedKernPairsWithoutAllowingGlyphRenumberingOrCff()
    {
        var source = FontEditor.Create(1000, "Kerning", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var kern = Convert.FromHexString("00000001000000140001000100060000000000010001FFCE");
        var font = source.BuildTrueType().WithTable("kern", kern);

        Assert.Throws<NotSupportedException>(() => FontEditor.From(font));
        foreach (var policy in new[] { FontEditorTablePolicy.Preserve, FontEditorTablePolicy.Drop })
        {
            var editor = FontEditor.FromWithTablePolicy(font, policy);
            Assert.Empty(editor.DroppedTables);
            editor.AddGlyph(Box(), 600, 0);
            Assert.Throws<NotSupportedException>(() => editor.RemoveGlyph(1));
            Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCff());
            var output = SfntFont.Read(editor.BuildTrueType().ToArray());
            Assert.Equal(kern, output.GetTable("kern").ToArray());
        }
    }

    [Fact]
    public void RejectsUnsafeOrMalformedKernTables()
    {
        var source = FontEditor.Create(1000, "Kerning", 800, -200).BuildTrueType();
        var kern = Convert.FromHexString("00000001000000140001000100060000000000000000FFCE");
        var unsupportedFormat = kern.ToArray();
        unsupportedFormat[8] = 2;
        var invalidGlyph = kern.ToArray();
        invalidGlyph[19] = 1;
        var truncated = kern[..^1];
        var duplicate = Convert.FromHexString("000000010000001A00010002000C0001000000000000FFCE00000000FFCE");
        Assert.Throws<NotSupportedException>(() =>
            FontEditor.FromWithTablePolicy(source.WithTable("kern", unsupportedFormat), FontEditorTablePolicy.Drop));
        Assert.Throws<InvalidDataException>(() =>
            FontEditor.FromWithTablePolicy(source.WithTable("kern", invalidGlyph), FontEditorTablePolicy.Drop));
        Assert.Throws<InvalidDataException>(() =>
            FontEditor.FromWithTablePolicy(source.WithTable("kern", truncated), FontEditorTablePolicy.Drop));
        Assert.Throws<InvalidDataException>(() =>
            FontEditor.FromWithTablePolicy(source.WithTable("kern", duplicate), FontEditorTablePolicy.Drop));
        var cff = FontEditor.Create(1000, "Kerning", 800, -200).BuildOpenTypeCff().WithTable("kern", kern);
        Assert.Throws<NotSupportedException>(() => FontEditor.FromWithTablePolicy(cff, FontEditorTablePolicy.Preserve));
    }

    private static SfntFont WithLinearThresholds(SfntFont font, byte[] thresholds)
    {
        var head = font.GetTable("head").ToArray();
        var flags = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(16));
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(16), (ushort)(flags | 0x10));
        var table = new byte[4 + thresholds.Length];
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(2), (ushort)thresholds.Length);
        thresholds.CopyTo(table, 4);
        return font.WithTable("head", head).WithTable("LTSH", table);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReusesGlyphIdsWithoutReusingExistingGlyphNames(bool trueType)
    {
        var source = FontEditor.Create(1000, "Unique Glyph Names", 800, -200);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        var font = trueType ? source.BuildTrueType() : source.BuildOpenTypeCff();
        var editor = FontEditor.From(font);

        editor.RemoveGlyph(1);
        editor.AddGlyph(new GlyphOutline([]), 0, 0);
        editor.RemoveGlyph(1);
        editor.AddGlyph(new GlyphOutline([]), 0, 0);

        var names = FontInfo.Read(editor.BuildTrueType()).Glyphs.Select(glyph => glyph.Name).ToArray();
        Assert.Equal(new[] { ".notdef", "gid00002_1", "gid00002_2" }, names);
        var cff = CffCharStrings.Read(editor.BuildOpenTypeCff());
        Assert.Equal(names, Enumerable.Range(0, cff.GlyphCount).Select(cff.GetGlyphName));
    }

    [Fact]
    public void PreservesTrueTypeGlyphNamesWhenGeneratingCff()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        var editor = FontEditor.From(source);
        var expected = FontInfo.Read(source);

        var output = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var actual = FontInfo.Read(output);

        Assert.Equal(expected.Glyphs.Select(glyph => glyph.Name), actual.Glyphs.Select(glyph => glyph.Name));
        Assert.Equal(expected.Characters.Mappings, actual.Characters.Mappings);
        Assert.Equal(0x00030000u, BinaryPrimitives.ReadUInt32BigEndian(output.GetTable("post").Span));
        Assert.Equal(32, output.GetTable("post").Length);
    }

    [Fact]
    public void RejectsCffConversionWhenGlyphZeroHasAnotherName()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        var post = source.GetTable("post").ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(post.AsSpan(34), 1);
        var editor = FontEditor.From(source.WithTable("post", post));

        Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCff());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EditsTrueTypeWithLegacyPostNames(bool format25)
    {
        var source = FontEditor.Create(1000, "Legacy Names", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 650, 0);
        source.MapCharacter('A', 1);
        source.MapCharacter('B', 2);
        var font = source.BuildTrueType();
        var post = font.GetTable("post").Span[..32].ToArray();
        if (format25)
        {
            Array.Resize(ref post, 39);
            BinaryPrimitives.WriteUInt32BigEndian(post, 0x00025000);
            BinaryPrimitives.WriteUInt16BigEndian(post.AsSpan(32), 3);
            post[36] = 0xff;
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(post, 0x00010000);
        }

        font = font.WithTable("post", post);
        var expectedNames = FontInfo.Read(font).Glyphs.Select(glyph => glyph.Name).ToArray();
        Assert.Equal(format25 ? new[] { ".notdef", ".null", ".null.1" } :
            new[] { ".notdef", ".null", "nonmarkingreturn" }, expectedNames);

        var editor = FontEditor.From(font);
        editor.RemoveGlyph(1);
        var added = editor.AddGlyph(Box(), 700, 0);
        editor.MapCharacter('C', added);
        var ttf = SfntFont.Read(editor.BuildTrueType().ToArray());
        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var names = new[] { expectedNames[0], expectedNames[2], "gid00002" };
        Assert.Equal(names, FontInfo.Read(ttf).Glyphs.Select(glyph => glyph.Name));
        Assert.Equal(names, FontInfo.Read(cff).Glyphs.Select(glyph => glyph.Name));
        Assert.Equal((ushort)1, CharacterMap.Read(ttf).Mappings['B']);
        Assert.Equal((ushort)2, CharacterMap.Read(cff).Mappings['C']);
        Assert.Equal(0x00020000u, BinaryPrimitives.ReadUInt32BigEndian(ttf.GetTable("post").Span));
    }

    [Fact]
    public void RejectsLegacyPostWithNonNotdefGlyphZero()
    {
        var font = FontEditor.Create(1000, "Legacy Names", 800, -200).BuildTrueType();
        var post = new byte[35];
        font.GetTable("post").Span[..32].CopyTo(post);
        BinaryPrimitives.WriteUInt32BigEndian(post, 0x00025000);
        BinaryPrimitives.WriteUInt16BigEndian(post.AsSpan(32), 1);
        post[34] = 1;

        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("post", post)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CharacterMappingLimitAppliesBeforeImportExpansion(bool trueType)
    {
        var source = FontEditor.Create(1000, "Mapping Budget", 800, -200);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        var original = trueType ? source.BuildTrueType() : source.BuildOpenTypeCff();
        var font = original.WithTable("cmap", ConstantCmap(0xD7FE, 0xE001, 1));

        var info = FontInfo.Read(font, 4096, 4);
        Assert.Equal(new[] { 0xD7FE, 0xD7FF, 0xE000, 0xE001 }, info.Glyphs[1].CodePoints);
        Assert.Equal(4, FontInfo.Read(font).Characters.Mappings.Count);
        Assert.Throws<NotSupportedException>(() => FontInfo.Read(font, 4096, 3));
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font, 100, 4096, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => FontInfo.Read(font, 4096, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => FontEditor.From(font, 100, 4096, -1));

        var editor = FontEditor.From(font, 100, 4096, 4);
        Assert.Equal(4, editor.CharacterMappings.Count);
        editor.MapCharacter('A', 1);
        Assert.Equal(5, editor.CharacterMappings.Count);

        var empty = original.WithTable("cmap", ConstantCmap(0x41, 0x41, 0));
        Assert.Empty(FontInfo.Read(empty, 4096, 0).Characters.Mappings);
        Assert.Empty(FontEditor.From(empty, 100, 4096, 0).CharacterMappings);
    }

    [Fact]
    public void RejectsFullUnicodeFormat13BeforeAllocatingExpandedMappings()
    {
        var source = FontEditor.Create(1000, "Large Mapping Budget", 800, -200);
        source.AddGlyph(new GlyphOutline([]), 0, 0);
        var font = source.BuildTrueType().WithTable("cmap", ConstantCmap(0, 0x10FFFF, 1));
        Assert.Equal(1_112_064, CharacterMap.Read(font).Mappings.Count);

        Assert.Throws<NotSupportedException>(() => FontInfo.Read(font, 4096, 1000));
        var before = GC.GetAllocatedBytesForCurrentThread();
        var error = Assert.Throws<NotSupportedException>(() => FontEditor.From(font, 100, 4096, 1000));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Contains("character mapping limit", error.Message);
        Assert.True(allocated < 128 * 1024, $"Rejecting the cmap allocated {allocated} bytes.");
    }

    private static byte[] ConstantCmap(uint start, uint end, uint glyphId)
    {
        var table = new byte[40];
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(4), 3);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(6), 10);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(8), 12);
        BinaryPrimitives.WriteUInt16BigEndian(table.AsSpan(12), 13);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(16), 28);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(24), 1);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(28), start);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(32), end);
        BinaryPrimitives.WriteUInt32BigEndian(table.AsSpan(36), glyphId);
        return table;
    }

    [Fact]
    public void CreatesAndEditsGlyphsAndUnicodeMappings()
    {
        var editor = FontEditor.Create(1000, "Editor Test", 800, -200);
        var firstGlyph = editor.AddGlyph(Box(), 600, 10);
        var secondGlyph = editor.AddGlyph(new GlyphOutline([]), 500, 0);
        editor.MapCharacter('A', firstGlyph);
        editor.MapCharacter('B', secondGlyph);
        editor.ReplaceGlyphOutline(secondGlyph, Box());
        editor.SetGlyphMetrics(secondGlyph, 520, 8);
        editor.SetFontMetrics(750, -250, 20, 700, 7);
        editor.RenameFamily("Edited Font");
        editor.RemoveGlyph(firstGlyph);

        Assert.Equal("Edited Font", editor.FamilyName);
        Assert.False(editor.CharacterMappings.ContainsKey('A'));
        Assert.Equal(1, editor.CharacterMappings['B']);

        var font = SfntFont.Read(editor.BuildTrueType().ToArray());
        var info = FontInfo.Read(font);
        Assert.Equal("Edited Font", Assert.Single(info.Names.Records, record => record.NameId == 1).Value);
        Assert.Equal((ushort)520, info.Glyphs[1].Metrics.AdvanceWidth);
        // 左边距按 SetGlyphMetrics 传入的 8 保留：静态 TrueType 允许 lsb 与 xMin 不同。
        Assert.Equal((short)8, info.Glyphs[1].Metrics.LeftSideBearing);
        Assert.Equal(1, info.Characters.Mappings['B']);
        Assert.Equal((ushort)700, info.Os2.WeightClass);
        Assert.Equal((short)750, info.Metrics.Ascender);
        AssertOutlineEqual(Box(), new TrueTypeGlyphReader(font).ReadGlyph(1));
    }

    [Fact]
    public void GeneratesReadableTrueTypeAndCffFonts()
    {
        var editor = CreateFont();

        var trueType = SfntFont.Read(editor.BuildTrueType().ToArray());
        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());

        Assert.Equal(GlyphOutlineKind.TrueType, trueType.OutlineKind);
        Assert.Equal(GlyphOutlineKind.Cff, cff.OutlineKind);
        Assert.Equal(1, CharacterMap.Read(trueType).Mappings['A']);
        Assert.Equal(1, CharacterMap.Read(cff).Mappings['A']);
        AssertOutlineEqual(Box(), new TrueTypeGlyphReader(trueType).ReadGlyph(1));
        AssertOutlineEqual(Box(), new CffGlyphReader(cff).ReadGlyph(1));
        Assert.Equal((ushort)600, FontMetrics.Read(trueType).GetGlyphMetrics(1).AdvanceWidth);
        Assert.Equal((ushort)600, FontMetrics.Read(cff).GetGlyphMetrics(1).AdvanceWidth);
    }

    [Fact]
    public void BuildsCffWithFullUnsignedAdvanceWidthRange()
    {
        var editor = FontEditor.Create(1000, "Wide Metrics", 800, -200);
        var zeroWidthGlyph = editor.AddGlyph(new GlyphOutline([]), 0, 0);
        var maximumWidthGlyph = editor.AddGlyph(new GlyphOutline([]), ushort.MaxValue, 0);

        var generated = editor.BuildOpenTypeCff();
        var metrics = FontMetrics.Read(generated);
        var reader = new CffGlyphReader(generated);

        Assert.Equal((ushort)0, metrics.GetGlyphMetrics(zeroWidthGlyph).AdvanceWidth);
        Assert.Equal(ushort.MaxValue, metrics.GetGlyphMetrics(maximumWidthGlyph).AdvanceWidth);
        Assert.Equal(0, reader.ReadGlyph(zeroWidthGlyph).DeclaredWidth);
        Assert.Equal((double)ushort.MaxValue, reader.ReadGlyph(maximumWidthGlyph).DeclaredWidth);
        Assert.Empty(reader.ReadGlyph(zeroWidthGlyph).Contours);
        Assert.Empty(reader.ReadGlyph(maximumWidthGlyph).Contours);
    }

    [Fact]
    public void RebuildsUnicodeRangesAndCompressesHorizontalMetrics()
    {
        var editor = FontEditor.Create(1000, "Metric Test", 800, -200);
        var latinGlyph = editor.AddGlyph(new GlyphOutline([]), 500, 0);
        var cjkGlyph = editor.AddGlyph(new GlyphOutline([]), 500, 0);
        editor.MapCharacter('A', latinGlyph);
        editor.MapCharacter(0x4E00, cjkGlyph);
        var font = editor.BuildTrueType();
        var os2 = font.GetTable("OS/2").Span;
        var hhea = font.GetTable("hhea").Span;
        var metrics = FontMetrics.Read(font);

        Assert.Equal(500, BinaryPrimitives.ReadInt16BigEndian(os2[2..]));
        Assert.Equal(0x41, BinaryPrimitives.ReadUInt16BigEndian(os2[64..]));
        Assert.Equal(0x4E00, BinaryPrimitives.ReadUInt16BigEndian(os2[66..]));
        Assert.Equal(1U, BinaryPrimitives.ReadUInt32BigEndian(os2[42..]) & 1);
        Assert.Equal(1U << 27, BinaryPrimitives.ReadUInt32BigEndian(os2[46..]) & (1U << 27));
        Assert.Equal(2, BinaryPrimitives.ReadUInt16BigEndian(hhea[34..]));
        Assert.Equal(10, font.GetTable("hmtx").Length);
        Assert.Equal((ushort)500, metrics.GetGlyphMetrics(latinGlyph).AdvanceWidth);
        Assert.Equal((ushort)500, metrics.GetGlyphMetrics(cjkGlyph).AdvanceWidth);
    }

    [Fact]
    public void RoundsTrueTypeCoordinatesAwayFromNegativeInfinityAtHalfValues()
    {
        var editor = FontEditor.Create(1000, "Rounding Test", 800, -200);
        var glyphId = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0.5, 0), [
                new LineSegment(new FontPoint(-1.5, 1.5)),
                new LineSegment(new FontPoint(0.5, 0))
            ])
        ]), 500, 0);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());
        var contour = new TrueTypeGlyphReader(generated).ReadGlyph(glyphId).Contours[0];

        Assert.Equal(new FontPoint(1, 0), contour.Start);
        Assert.Equal(new LineSegment(new FontPoint(-1, 2)), contour.Segments[0]);
    }

    [Theory]
    [InlineData("latin/base.ttf", GlyphOutlineKind.TrueType)]
    [InlineData("latin/fixture-cff.otf", GlyphOutlineKind.Cff)]
    public void EditsAndRegeneratesSupportedStaticFonts(string fileName, GlyphOutlineKind sourceKind)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath(fileName)));
        Assert.Equal(sourceKind, source.OutlineKind);
        var editor = FontEditor.From(source);
        var addedGlyph = editor.AddGlyph(Box(), 600, 0);
        editor.MapCharacter(0x1F600, addedGlyph);
        editor.SetGlyphMetrics(addedGlyph, 610, 3);

        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());
        var generatedCff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());

        Assert.True(CharacterMap.Read(generated).TryGetGlyphId(0x1F600, out var glyphId));
        Assert.Equal((ushort)addedGlyph, glyphId);
        Assert.Equal((ushort)610, FontMetrics.Read(generated).GetGlyphMetrics(glyphId).AdvanceWidth);
        AssertOutlineEqual(Box(), new TrueTypeGlyphReader(generated).ReadGlyph(glyphId));
        Assert.True(CharacterMap.Read(generatedCff).TryGetGlyphId(0x1F600, out var cffGlyphId));
        Assert.Equal(glyphId, cffGlyphId);
        Assert.Equal((ushort)610, FontMetrics.Read(generatedCff).GetGlyphMetrics(cffGlyphId).AdvanceWidth);
        // CFF 的 charstring 坐标就是字形原点下的绝对位置，渲染器不会按 hmtx lsb 平移；
        // 为了让两种格式的墨迹都落在 lsb（这里是 3），CFF 输出把轮廓整体平移了 3。
        Assert.Equal((short)3, FontMetrics.Read(generatedCff).GetGlyphMetrics(cffGlyphId).LeftSideBearing);
        AssertOutlineTranslated(Box(), new CffGlyphReader(generatedCff).ReadGlyph(cffGlyphId), 3);
    }

    [Fact]
    public void ClearsLsbAtOriginFlagWhenEditedMetricsNoLongerMatchBounds()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        var head = source.GetTable("head").ToArray();
        head[17] |= 0x02; // head.flags bit 1: 每个字形的 pp1 为 0，要求 lsb 等于 xMin
        var editor = FontEditor.From(source.WithTable("head", head));
        editor.SetGlyphMetrics(3, 500, 100);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());

        // 编辑后的 lsb 不再等于 glyf 头部 xMin，标志必须清掉，否则声明与实际内容矛盾。
        Assert.Equal(0, generated.GetTable("head").Span[17] & 0x02);
        Assert.Equal((short)100, FontMetrics.Read(generated).GetGlyphMetrics(3).LeftSideBearing);
        Assert.NotEqual(100, ReadGlyphHeader(generated, 3)!.Value.XMin);
    }

    [Fact]
    public void PositionsCffGlyphsAtDeclaredLeftSideBearing()
    {
        var editor = FontEditor.Create(1000, "Cff Bearings", 800, -200);
        var glyph = editor.AddGlyph(Box(), 600, 0);
        editor.SetGlyphMetrics(glyph, 650, 100);

        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var cffGlyph = new CffGlyphReader(cff).ReadGlyph(glyph);
        Assert.Equal(100d, GlyphGeometry.GetBounds(cffGlyph)!.Value.XMin, 0.02);
        Assert.Equal((short)100, FontMetrics.Read(cff).GetGlyphMetrics(glyph).LeftSideBearing);

        // TrueType 不改坐标：头部 xMin 仍是 0，pp1 = xMin - lsb = -100，墨迹左缘照样落在 lsb。
        var trueType = SfntFont.Read(editor.BuildTrueType().ToArray());
        Assert.Equal((short)0, ReadGlyphHeader(trueType, glyph)!.Value.XMin);
        Assert.Equal((short)100, FontMetrics.Read(trueType).GetGlyphMetrics(glyph).LeftSideBearing);
        // CFF 平移后字体包围盒随之更新，否则 head/FontBBox 会指向平移前的位置。
        var cffHead = cff.GetTable("head").Span;
        Assert.Equal((short)100, BinaryPrimitives.ReadInt16BigEndian(cffHead[36..]));
        Assert.Equal((short)600, BinaryPrimitives.ReadInt16BigEndian(cffHead[40..]));
    }

    [Fact]
    public void AlignsCffAndTrueTypeInkWhenControlPointsExceedInkBounds()
    {
        // 二次曲线的控点在 x=-100，实际墨迹左缘在 -25：TrueType 的 xMin 取全部点（含控点），
        // CFF 的渲染位置必须按同一个 xMin 平移，否则两边会差出「墨迹 - 控点」的距离。
        var curve = new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new QuadraticSegment(new FontPoint(-100, 100), new FontPoint(200, 0)),
                new LineSegment(new FontPoint(0, 0))
            ])
        ]);
        var editor = FontEditor.Create(1000, "Curve", 800, -200);
        var glyph = editor.AddGlyph(curve, 400, 0);
        editor.MapCharacter('A', glyph);

        var trueType = SfntFont.Read(editor.BuildTrueType().ToArray());
        Assert.Equal((short)-100, ReadGlyphHeader(trueType, glyph)!.Value.XMin);
        Assert.Equal((short)0, FontMetrics.Read(trueType).GetGlyphMetrics(glyph).LeftSideBearing);

        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var ink = GlyphGeometry.GetBounds(new CffGlyphReader(cff).ReadGlyph(glyph))!;
        // TrueType 渲染左缘 = 墨迹左缘(-25) - pp1(-100) = 75；CFF 必须同为 75。
        Assert.Equal(75d, ink.Value.XMin, 0.5);
        Assert.Equal((short)0, FontMetrics.Read(cff).GetGlyphMetrics(glyph).LeftSideBearing);
    }

    [Fact]
    public void ResavesCffSourceWithoutMovingOutlines()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/fixture-cff.otf")));
        var editor = FontEditor.From(source);
        var generated = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var sourceReader = new CffGlyphReader(source);
        var generatedReader = new CffGlyphReader(generated);
        for (var glyphId = 0; glyphId < editor.GlyphCount; glyphId++)
        {
            AssertOutlineEqual(sourceReader.ReadGlyph(glyphId), generatedReader.ReadGlyph(glyphId));
        }
    }

    [Fact]
    public void CffFontBoundsCoverFractionalOutlines()
    {
        var outline = new GlyphOutline([
            new GlyphContour(new FontPoint(-0.4, 0), [
                new LineSegment(new FontPoint(100.4, 0)),
                new LineSegment(new FontPoint(100.4, 50)),
                new LineSegment(new FontPoint(-0.4, 50)),
                new LineSegment(new FontPoint(-0.4, 0))
            ])
        ]);
        var editor = FontEditor.Create(1000, "Fraction", 800, -200);
        var glyph = editor.AddGlyph(outline, 200, 0);
        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());

        // 包围盒不能小于实际轮廓：按未取整的点范围取 floor/ceil，而不是先取整再算。
        var ink = GlyphGeometry.GetBounds(new CffGlyphReader(cff).ReadGlyph(glyph))!.Value;
        var head = cff.GetTable("head").Span;
        Assert.True(BinaryPrimitives.ReadInt16BigEndian(head[36..]) <= ink.XMin);
        Assert.True(BinaryPrimitives.ReadInt16BigEndian(head[40..]) >= ink.XMax);
    }

    [Fact]
    public void WritesCffOutlinesBeyondTrueTypePointLimit()
    {
        var segments = new List<OutlineSegment>(66000);
        for (var index = 1; index <= 66000; index++)
        {
            segments.Add(new LineSegment(new FontPoint(index % 500, index % 700)));
        }

        var editor = FontEditor.Create(1000, "Big", 800, -200);
        editor.AddGlyph(new GlyphOutline([new GlyphContour(new FontPoint(0, 0), segments)]), 600, 0);

        // CFF 没有 65535 点限制，写出不应该继承 TrueType 的点数检查。
        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        Assert.Equal(2, CffCharStrings.Read(cff).GlyphCount);
        Assert.Throws<InvalidOperationException>(() => editor.BuildTrueType());
    }

    [Fact]
    public void WritesAndResavesCffWithControlPointsOutsideTrueTypeRange()
    {
        var editor = FontEditor.Create(1000, "Cff Coordinates", 800, -200);
        var glyph = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new QuadraticSegment(new FontPoint(32767.6, 100), new FontPoint(0, 200)),
                new LineSegment(new FontPoint(0, 0))
            ])
        ]), 20000, 0);

        var cff = editor.BuildOpenTypeCff();
        Assert.Throws<InvalidOperationException>(() => editor.BuildTrueType());
        var original = new CffGlyphReader(cff).ReadGlyph(glyph);
        var rebuilt = FontEditor.From(cff).BuildOpenTypeCff();
        AssertOutlineEqual(original, new CffGlyphReader(rebuilt).ReadGlyph(glyph));
    }

    [Fact]
    public void AlignsCffAndTrueTypeInkWhenCubicControlPointsShiftOnConversion()
    {
        // 三次曲线的原始控点 x=-100，转成二次后控点位置会变；CFF 的平移量必须按
        // TrueType 转换后的点范围算，否则两边渲染位置会相差几十个单位。
        var curve = new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new CubicSegment(new FontPoint(-100, 100), new FontPoint(200, 100), new FontPoint(200, 0)),
                new LineSegment(new FontPoint(0, 0))
            ])
        ]);
        var editor = FontEditor.Create(1000, "Cubic", 800, -200);
        var glyph = editor.AddGlyph(curve, 400, 0);

        var trueType = SfntFont.Read(editor.BuildTrueType().ToArray());
        var trueTypeInk = GlyphGeometry.GetBounds(new TrueTypeGlyphReader(trueType).ReadGlyph(glyph))!;
        // TrueType 的原始坐标要按 pp1 = 头部 xMin - lsb 平移才是渲染位置。
        var header = ReadGlyphHeader(trueType, glyph)!.Value;
        var renderedTrueTypeLeft = trueTypeInk.Value.XMin +
            (FontMetrics.Read(trueType).GetGlyphMetrics(glyph).LeftSideBearing - header.XMin);
        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var cffInk = GlyphGeometry.GetBounds(new CffGlyphReader(cff).ReadGlyph(glyph))!;

        // 允许二次近似的误差（TrueTypeCurveError = 0.6），但不能是控点口径错位那种整字级偏差。
        Assert.True(Math.Abs(cffInk.Value.XMin - renderedTrueTypeLeft) < 2,
            $"CFF ink {cffInk.Value.XMin} vs TrueType rendered ink {renderedTrueTypeLeft}");
    }

    [Fact]
    public void PreservesClosedCubicConversionAndCrossFormatPosition()
    {
        var start = new FontPoint(0, 0);
        var outline = new GlyphOutline([
            new GlyphContour(start, [
                new CubicSegment(new FontPoint(1200, 1600), new FontPoint(-1200, 1600), start)
            ])
        ]);
        var editor = FontEditor.Create(1000, "Closed Cubic", 800, -200);
        var glyph = editor.AddGlyph(outline, 1000, 100);

        var trueType = editor.BuildTrueType();
        var contour = Assert.Single(new TrueTypeGlyphReader(trueType).ReadGlyph(glyph).Contours);
        Assert.True(contour.Segments.Count > 1);
        Assert.Equal(start, contour.Segments[^1].End);
        var header = ReadGlyphHeader(trueType, glyph)!.Value;
        var trueTypeBounds = GlyphGeometry.GetBounds(new TrueTypeGlyphReader(trueType).ReadGlyph(glyph))!.Value;
        var cffBounds = GlyphGeometry.GetBounds(new CffGlyphReader(editor.BuildOpenTypeCff()).ReadGlyph(glyph))!.Value;
        Assert.True(Math.Abs(cffBounds.XMin - (trueTypeBounds.XMin + 100 - header.XMin)) < 2);
    }

    [Fact]
    public void KeepsCffSourcePositionWhenOutlineIsResubmittedUnchanged()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/fixture-cff.otf")));
        var sourceReader = new CffGlyphReader(source);
        var editor = FontEditor.From(source);
        for (var glyphId = 0; glyphId < editor.GlyphCount; glyphId++)
        {
            editor.ReplaceGlyphOutline(glyphId, sourceReader.ReadGlyph(glyphId));
        }

        var generated = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var generatedReader = new CffGlyphReader(generated);
        for (var glyphId = 0; glyphId < editor.GlyphCount; glyphId++)
        {
            AssertOutlineEqual(sourceReader.ReadGlyph(glyphId), generatedReader.ReadGlyph(glyphId));
        }
    }

    [Fact]
    public void KeepsCffCoordinateSystemWhenReplacingOutline()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/fixture-cff.otf")));
        var editor = FontEditor.From(source);
        var glyph = editor.CharacterMappings['B'];
        var original = new CffGlyphReader(source).ReadGlyph(glyph);
        var replacement = GlyphTransforms.Apply(original, new GlyphTransform(1, 0, 0, 1, 0, 10));

        editor.ReplaceGlyphOutline(glyph, replacement);

        var generated = editor.BuildOpenTypeCff();
        AssertOutlineEqual(replacement, new CffGlyphReader(generated).ReadGlyph(glyph));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(348)]
    public void AppliesEditedMetricsToCffSourceGlyphs(int delta)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/fixture-cff.otf")));
        var editor = FontEditor.From(source);
        var glyph = editor.CharacterMappings['B'];
        var sourceMetrics = FontMetrics.Read(source).GetGlyphMetrics(glyph);
        var newBearing = checked((short)(sourceMetrics.LeftSideBearing + delta));
        editor.SetGlyphMetrics(glyph, sourceMetrics.AdvanceWidth, newBearing);

        var trueType = SfntFont.Read(editor.BuildTrueType().ToArray());
        var trueTypeMetrics = FontMetrics.Read(trueType);
        var trueTypeInk = GlyphGeometry.GetBounds(new TrueTypeGlyphReader(trueType).ReadGlyph(glyph))!;
        var header = ReadGlyphHeader(trueType, glyph)!.Value;
        Assert.Equal(header.XMin + delta, trueTypeMetrics.GetGlyphMetrics(glyph).LeftSideBearing);
        var renderedTrueTypeLeft = trueTypeInk.Value.XMin +
            (trueTypeMetrics.GetGlyphMetrics(glyph).LeftSideBearing - header.XMin);

        var cff = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        Assert.Equal(newBearing, FontMetrics.Read(cff).GetGlyphMetrics(glyph).LeftSideBearing);
        var cffInk = GlyphGeometry.GetBounds(new CffGlyphReader(cff).ReadGlyph(glyph))!;
        Assert.True(Math.Abs(cffInk.Value.XMin - renderedTrueTypeLeft) < 2,
            $"CFF ink {cffInk.Value.XMin} vs TrueType rendered ink {renderedTrueTypeLeft}");
        var sourceInk = GlyphGeometry.GetBounds(new CffGlyphReader(source).ReadGlyph(glyph))!;
        Assert.Equal(sourceInk.Value.XMin + delta, cffInk.Value.XMin, 0.02);

        editor.SetGlyphMetrics(glyph, sourceMetrics.AdvanceWidth, sourceMetrics.LeftSideBearing);
        var restored = editor.BuildOpenTypeCff();
        AssertOutlineEqual(
            new CffGlyphReader(source).ReadGlyph(glyph),
            new CffGlyphReader(restored).ReadGlyph(glyph));
        var restoredTrueType = editor.BuildTrueType();
        Assert.Equal(ReadGlyphHeader(restoredTrueType, glyph)!.Value.XMin,
            FontMetrics.Read(restoredTrueType).GetGlyphMetrics(glyph).LeftSideBearing);
    }

    [Fact]
    public void RejectsCffBearingConversionOutsideTrueTypeRange()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/fixture-cff.otf")));
        var editor = FontEditor.From(source);
        var glyph = editor.CharacterMappings['B'];
        var advance = FontMetrics.Read(source).GetGlyphMetrics(glyph).AdvanceWidth;
        editor.SetGlyphMetrics(glyph, advance, short.MinValue);

        var error = Assert.Throws<InvalidOperationException>(() => editor.BuildTrueType());
        Assert.Contains("metric", error.Message);
    }

    [Theory]
    [InlineData("latin/fixture-cff.otf")]
    [InlineData("latin/base.ttf")]
    public void WritesTrueTypeBoundsConsistentWithLeftSideBearings(string fileName)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath(fileName)));
        var editor = FontEditor.From(source);
        editor.AddGlyph(Box(), 600, 40);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());
        var metrics = FontMetrics.Read(generated);
        var sourceMetrics = FontMetrics.Read(source);
        var reader = new TrueTypeGlyphReader(generated);

        for (var glyphId = 0; glyphId < metrics.GlyphCount; glyphId++)
        {
            var header = ReadGlyphHeader(generated, glyphId);
            var lsb = metrics.GetGlyphMetrics(glyphId).LeftSideBearing;
            if (header is null)
            {
                continue;
            }

            // 静态 TrueType 不要求 lsb 等于 xMin：区别是 pp1 = xMin - lsb。
            // TrueType 来源保留输入左边距；CFF 来源的 lsb 不参与 CFF 摆放，转换时取头部
            // xMin（pp1 = 0），渲染位置与原 CFF 一致。
            if (glyphId < sourceMetrics.GlyphCount && source.OutlineKind == GlyphOutlineKind.Cff)
            {
                Assert.Equal(header.Value.XMin, lsb);
            }
            else if (glyphId < sourceMetrics.GlyphCount)
            {
                Assert.Equal(sourceMetrics.GetGlyphMetrics(glyphId).LeftSideBearing, lsb);
            }
            else
            {
                Assert.Equal((short)40, lsb);
            }

            var bounds = GlyphGeometry.GetBounds(reader.ReadGlyph(glyphId));
            Assert.NotNull(bounds);
            var ink = bounds!.Value;
            // 头部 bbox 覆盖全部点（含二次控点），必须能够容纳实际墨迹。
            Assert.True(header.Value.XMin <= ink.XMin && header.Value.XMax >= ink.XMax);
            Assert.True(header.Value.YMin <= ink.YMin && header.Value.YMax >= ink.YMax);

            if (glyphId < sourceMetrics.GlyphCount)
            {
                var sourceBounds = GlyphGeometry.GetBounds(source.OutlineKind == GlyphOutlineKind.Cff
                    ? new CffGlyphReader(source).ReadGlyph(glyphId)
                    : new TrueTypeGlyphReader(source).ReadGlyph(glyphId));
                if (sourceBounds is { } expected)
                {
                    Assert.Equal(expected.XMin, ink.XMin, 1.5);
                    Assert.Equal(expected.YMin, ink.YMin, 1.5);
                    Assert.Equal(expected.XMax, ink.XMax, 1.5);
                    Assert.Equal(expected.YMax, ink.YMax, 1.5);
                }
            }
        }
    }

    [Fact]
    public void RejectsUnpreservedFontTablesAndDeletingNotdef()
    {
        var font = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        var withLayout = font.WithTable("GPOS", Array.Empty<byte>());

        Assert.Throws<InvalidDataException>(() => FontEditor.From(withLayout));
        Assert.Throws<ArgumentException>(() => CreateFont().RemoveGlyph(0));
    }

    [Theory]
    [InlineData("latin/base.ttf")]
    [InlineData("latin/base.otf")]
    public void PreservesStaticSubstitutionsWithoutChangingGlyphOrder(string fileName)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath(fileName)));
        var gsub = SyntheticGsub();
        var editor = FontEditor.From(source.WithTable("GSUB", gsub));
        editor.RenameFamily("Substitution Test");
        editor.ReplaceGlyphOutline(34, Box());
        var appendedGlyph = editor.AddGlyph(Box(), 600, 0);
        editor.MapCharacter(0x2605, appendedGlyph);

        Assert.Equal(FontMetrics.Read(source).GlyphCount, appendedGlyph);
        Assert.Throws<NotSupportedException>(() => editor.RemoveGlyph(34));
        foreach (var output in new[] { editor.BuildTrueType(), editor.BuildOpenTypeCff() })
        {
            var reopened = SfntFont.Read(output.ToArray());
            Assert.Equal(gsub, reopened.GetTable("GSUB").ToArray());
            Assert.Equal(appendedGlyph, CharacterMap.Read(reopened).Mappings[0x2605]);
        }
    }

    [Fact]
    public void RejectsUnsupportedOrTruncatedSubstitutionTables()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        Assert.Throws<InvalidDataException>(() => FontEditor.From(source.WithTable("GSUB", new byte[4])));
        var unsupported = Convert.FromHexString("00020000000A000C000E000000000000");
        Assert.Throws<NotSupportedException>(() => FontEditor.From(source.WithTable("GSUB", unsupported)));

        var unknownLookup = SyntheticGsub();
        BinaryPrimitives.WriteUInt16BigEndian(unknownLookup.AsSpan(48), 9);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(source.WithTable("GSUB", unknownLookup)));

        var unknownFormat = SyntheticGsub();
        BinaryPrimitives.WriteUInt16BigEndian(unknownFormat.AsSpan(56), 3);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(source.WithTable("GSUB", unknownFormat)));

        var truncatedLookup = SyntheticGsub();
        BinaryPrimitives.WriteUInt16BigEndian(truncatedLookup.AsSpan(46), ushort.MaxValue);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(source.WithTable("GSUB", truncatedLookup)));
    }

    private static byte[] SyntheticGsub() => Convert.FromHexString(
        "00010000000A001E002C000144464C540008000400000000FFFF000100000001" +
        "73616C740008000000010000000100040001000000010008000100060001000100010022");

    [Fact]
    public void AcceptsSignatureAndGridFitTablesAndDropsTheInvalidatedSignature()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        var gasp = new byte[] { 0, 0, 0, 0 };
        var font = source.WithTable("gasp", gasp)
            .WithTable("DSIG", new byte[] { 0, 0, 0, 1, 0, 0, 0, 0 });

        var editor = FontEditor.From(font);
        var trueType = editor.BuildTrueType();
        var cff = editor.BuildOpenTypeCff();

        Assert.Equal(new[] { "DSIG" }, editor.DroppedTables);
        Assert.DoesNotContain("DSIG", trueType.TableTags);
        Assert.DoesNotContain("DSIG", cff.TableTags);
        Assert.Equal(gasp, trueType.GetTable("gasp").ToArray());
        Assert.Equal(gasp, cff.GetTable("gasp").ToArray());
    }

    [Fact]
    public void RejectsInvalidUnicodeMappings()
    {
        var editor = FontEditor.Create(1000, "Editor Test", 800, -200);
        var glyphId = editor.AddGlyph(new GlyphOutline([]), 400, 0);

        Assert.Throws<ArgumentOutOfRangeException>(() => editor.MapCharacter(0xD800, glyphId));
        Assert.Throws<ArgumentException>(() => editor.MapCharacter('A', 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => editor.MapCharacter('A', 2));
    }

    [Fact]
    public void ConvertsCubicCurvesToQuadraticsWithinTheRequestedTolerance()
    {
        var curve = new CubicSegment(
            new FontPoint(100.0 / 3, 100.0 / 3),
            new FontPoint(200.0 / 3, 100.0 / 3),
            new FontPoint(100, 0));

        var converted = CubicCurveConverter.Convert(curve, new FontPoint(0, 0));

        Assert.Equal(new[] { new QuadraticSegment(new FontPoint(50, 50), curve.End) }, converted);
        var complexCurve = new CubicSegment(
            new FontPoint(0, 100), new FontPoint(100, 100), new FontPoint(100, 0));
        var pieces = CubicCurveConverter.Convert(complexCurve, new FontPoint(0, 0));
        Assert.True(pieces.Count > 1);
        Assert.Equal(0, pieces.Count & (pieces.Count - 1));

        for (var pieceIndex = 0; pieceIndex < pieces.Count; pieceIndex++)
        {
            var start = pieceIndex == 0 ? new FontPoint(0, 0) : pieces[pieceIndex - 1].End;
            for (var sample = 0; sample <= 100; sample++)
            {
                var localT = sample / 100.0;
                var source = EvaluateCubic(
                    new FontPoint(0, 0), complexCurve.Control1, complexCurve.Control2, complexCurve.End,
                    (pieceIndex + localT) / pieces.Count);
                var approximation = EvaluateQuadratic(start, pieces[pieceIndex].Control, pieces[pieceIndex].End, localT);
                Assert.InRange(Math.Abs(source.X - approximation.X), 0, 0.600001);
                Assert.InRange(Math.Abs(source.Y - approximation.Y), 0, 0.600001);
            }
        }

        var editor = FontEditor.Create(1000, "Curve Test", 800, -200);
        var glyphId = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                complexCurve,
                new LineSegment(new FontPoint(0, 0))
            ])
        ]), 600, 0);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());
        var generatedCurve = new TrueTypeGlyphReader(generated).ReadGlyph(glyphId);
        var quadraticPieces = generatedCurve.Contours[0].Segments.OfType<QuadraticSegment>().ToArray();
        Assert.True(quadraticPieces.Length > 1);
        Assert.Equal(0, quadraticPieces.Length & (quadraticPieces.Length - 1));

        for (var pieceIndex = 0; pieceIndex < quadraticPieces.Length; pieceIndex++)
        {
            var start = pieceIndex == 0 ? new FontPoint(0, 0) : quadraticPieces[pieceIndex - 1].End;
            for (var sample = 0; sample <= 100; sample++)
            {
                var localT = sample / 100.0;
                var source = EvaluateCubic(
                    new FontPoint(0, 0), complexCurve.Control1, complexCurve.Control2, complexCurve.End,
                    (pieceIndex + localT) / quadraticPieces.Length);
                var approximation = EvaluateQuadratic(
                    start, quadraticPieces[pieceIndex].Control, quadraticPieces[pieceIndex].End, localT);
                Assert.InRange(Math.Abs(source.X - approximation.X), 0, 0.600001);
                Assert.InRange(Math.Abs(source.Y - approximation.Y), 0, 0.600001);
            }
        }
    }

    [Fact]
    public void OmitsOnCurvePointsThatMatchTheImpliedMidpoint()
    {
        var editor = FontEditor.Create(1000, "Implied Points", 800, -200);
        // 中段终点 (200,0) 正好是两个控点的中点：应省略该 on-curve 点。
        var implied = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new QuadraticSegment(new FontPoint(100, 0), new FontPoint(200, 0)),
                new QuadraticSegment(new FontPoint(300, 0), new FontPoint(400, 0)),
                new LineSegment(new FontPoint(0, 0))
            ])
        ]), 500, 0);
        // 中段终点偏离中点 10 个单位：必须显式写出，不能当成隐含点。
        var explicitPoint = editor.AddGlyph(new GlyphOutline([
            new GlyphContour(new FontPoint(0, 0), [
                new QuadraticSegment(new FontPoint(100, 0), new FontPoint(210, 0)),
                new QuadraticSegment(new FontPoint(300, 0), new FontPoint(400, 0)),
                new LineSegment(new FontPoint(0, 0))
            ])
        ]), 500, 0);

        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());

        // start + 两个控点 + 末尾 on-curve 点。
        Assert.Equal(4, ReadPointCount(generated, implied));
        Assert.Equal(5, ReadPointCount(generated, explicitPoint));
        var reader = new TrueTypeGlyphReader(generated);
        Assert.Equal(3, reader.ReadGlyph(implied).Contours[0].Segments.Count);
        Assert.Equal(3, reader.ReadGlyph(explicitPoint).Contours[0].Segments.Count);
    }

    [Fact]
    public void RebuildingUneditedTrueTypeFontKeepsPointCountFromGrowing()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.ttf")));
        var editor = FontEditor.From(source);
        var generated = SfntFont.Read(editor.BuildTrueType().ToArray());

        var sourcePoints = 0;
        var generatedPoints = 0;
        for (var glyphId = 0; glyphId < FontMetrics.Read(source).GlyphCount; glyphId++)
        {
            var sourceCount = ReadPointCount(source, glyphId);
            if (sourceCount > 0)
            {
                sourcePoints += sourceCount;
            }

            var generatedCount = ReadPointCount(generated, glyphId);
            if (generatedCount > 0)
            {
                generatedPoints += generatedCount;
            }
        }

        Assert.True(sourcePoints > 0);
        // 只有「中点隐含点」会被省略，不允许出现「显式写点」带来的膨胀。
        Assert.True(generatedPoints <= sourcePoints,
            $"generated {generatedPoints} points, source {sourcePoints} points");
    }

    [Fact]
    public void RenameFamilyUpdatesEveryNameRecordIncludingMacintoshAndUniqueIdentifier()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var editor = FontEditor.From(source);
        editor.RenameFamily("Acceptance Font");

        var generated = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var names = FontNames.Read(generated);

        var familyRecords = names.Records.Where(record => record.NameId is 1 or 4).ToArray();
        Assert.NotEmpty(familyRecords);
        Assert.All(familyRecords, record => Assert.Contains("Acceptance", record.Value));
        Assert.All(names.Records.Where(record => record.NameId == 6),
            record => Assert.Equal("AcceptanceFontRegular", record.Value));
        var staleRecords = names.Records.Where(record =>
            record.NameId is 1 or 3 or 4 or 6 &&
            record.Value.Contains("SangHand-Latin", StringComparison.Ordinal)).ToArray();
        Assert.Empty(staleRecords);
    }

    [Fact]
    public void RenameFamilyEncodesMacRomanCharactersBeyondAscii()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var editor = FontEditor.From(source);
        editor.RenameFamily("Café Font");

        var generated = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var macRecord = FontNames.Read(generated).Records
            .First(record => record.PlatformId == 1 && record.EncodingId == 0 && record.NameId == 1);
        // é 在 Mac Roman 里是 0x8E，必须编码保存，不能因为不是 ASCII 就丢弃。
        Assert.Equal("Café Font", macRecord.Value);
        var rawRecord = ReadRawNameRecords(generated)
            .First(record => record.PlatformId == 1 && record.EncodingId == 0 && record.NameId == 1);
        Assert.Contains((byte)0x8E, rawRecord.Data);
    }

    [Fact]
    public void RenameFamilyPreservesMacintoshRecordsInOtherEncodings()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var localized = "Test Localized"u8.ToArray();
        // Mac Japanese（平台 1、编码 1）是本地化专用记录：改名不能重写成 Mac Roman，也不能删除。
        var font = AddNameRecord(source, 1, 1, 11, 1, localized);
        var editor = FontEditor.From(font);
        editor.RenameFamily("Acceptance Font");

        var generated = SfntFont.Read(editor.BuildOpenTypeCff().ToArray());
        var record = ReadRawNameRecords(generated)
            .Single(record => record.PlatformId == 1 && record.EncodingId == 1 && record.NameId == 1);
        Assert.Equal(localized, record.Data);
    }

    [Fact]
    public void RejectsLineBreakInIdentifierNames()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var brokenPostScriptName = Encoding.BigEndianUnicode.GetBytes("SangHand\r\nLatin");
        var font = AddNameRecord(source, 3, 1, 0x409, 6, brokenPostScriptName);

        Assert.Throws<InvalidDataException>(() => FontEditor.From(font));
    }

    [Fact]
    public void KeepsMultiLineDescriptiveNamesWhenEditing()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var sampleText = Encoding.BigEndianUnicode.GetBytes("第一行\r\n第二行");
        var font = AddNameRecord(source, 3, 1, 0x409, 19, sampleText);

        var editor = FontEditor.From(font);
        var generated = editor.BuildOpenTypeCff();

        var record = ReadRawNameRecords(generated).Single(entry => entry.NameId == 19);
        Assert.Equal(sampleText, record.Data);
        Assert.Empty(FontNames.Read(generated).Issues);
    }

    [Fact]
    public void PreservesUndecodableNameRecordsWhileEditing()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var invalidUnicode = new byte[] { 0xD8, 0x00 };
        var macUndecodable = new byte[] { 0x80, 0x81 };
        var font = AddNameRecord(source, 3, 1, 0x409, 30, invalidUnicode);
        font = AddNameRecord(font, 1, 9, 0, 31, macUndecodable);

        var editor = FontEditor.From(font);
        var generated = editor.BuildOpenTypeCff();
        var records = ReadRawNameRecords(generated);

        Assert.Equal(invalidUnicode, records.Single(record => record.NameId == 30).Data);
        Assert.Equal(macUndecodable, records.Single(record => record.NameId == 31).Data);
        Assert.Equal(2, FontNames.Read(generated).Issues.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreservesFormatOneLanguageTagsAndOpaqueRecords(bool trueType)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var invalidUnicode = new byte[] { 0xD8, 0x00 };
        var unsupportedEncoding = new byte[] { 0x80, 0x81 };
        source = AddNameRecord(source, 3, 1, 0x409, 30, invalidUnicode);
        source = AddNameRecord(source, 1, 9, 0, 31, unsupportedEncoding);
        var font = WithLanguageTags(source, ["en-US", "zh-Hans", "fr"]);
        var editor = FontEditor.From(font);
        editor.RenameFamily("Tagged Font");

        var result = trueType ? editor.BuildTrueType() : editor.BuildOpenTypeCff();
        var generated = SfntFont.Read(result.ToArray());
        var table = generated.GetTable("name").Span;
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(table));
        Assert.Equal(new[] { "en-US", "zh-Hans", "fr" }, ReadLanguageTags(generated));
        var names = FontNames.Read(generated);
        var families = names.Records.Where(record =>
            record.PlatformId == 3 && record.NameId == 1 && record.LanguageId == 0x8000).ToArray();
        Assert.NotEmpty(families);
        Assert.All(families, family =>
        {
            Assert.Equal("Tagged Font", family.Value);
            Assert.Equal("en-US", family.LanguageTag);
        });
        var raw = ReadRawNameRecords(generated);
        var invalid = Assert.Single(raw, record => record.NameId == 30);
        var opaque = Assert.Single(raw, record => record.NameId == 31);
        Assert.Equal((ushort)0x8000, invalid.LanguageId);
        Assert.Equal(invalidUnicode, invalid.Data);
        Assert.Equal((ushort)0x8001, opaque.LanguageId);
        Assert.Equal(unsupportedEncoding, opaque.Data);
        Assert.Equal(2, names.Issues.Count);
    }

    [Fact]
    public void PreservesEmptyFormatOneLanguageTagList()
    {
        var source = FontEditor.Create(1000, "Empty Tags", 800, -200).BuildTrueType();
        var font = WithLanguageTags(source, []);
        var generated = FontEditor.From(font).BuildTrueType();

        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(generated.GetTable("name").Span));
        Assert.Empty(ReadLanguageTags(generated));
        Assert.Equal(FontNames.Read(font).Records, FontNames.Read(generated).Records);
    }

    private static SfntFont WithLanguageTags(SfntFont font, string[] tags)
    {
        var original = font.GetTable("name").Span;
        var count = BinaryPrimitives.ReadUInt16BigEndian(original[2..]);
        var oldStorage = BinaryPrimitives.ReadUInt16BigEndian(original[4..]);
        var oldStorageLength = original.Length - oldStorage;
        var encoded = tags.Select(Encoding.BigEndianUnicode.GetBytes).ToArray();
        var storage = 6 + count * 12 + 2 + tags.Length * 4;
        var data = new byte[storage + oldStorageLength + encoded.Sum(tag => tag.Length)];
        BinaryPrimitives.WriteUInt16BigEndian(data, 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), count);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), checked((ushort)storage));
        original.Slice(6, count * 12).CopyTo(data.AsSpan(6));
        if (tags.Length > 0)
        {
            for (var index = 0; index < count; index++)
            {
                var record = data.AsSpan(6 + index * 12, 12);
                var platform = BinaryPrimitives.ReadUInt16BigEndian(record);
                var id = BinaryPrimitives.ReadUInt16BigEndian(record[6..]);
                if (platform == 3 && id is 1 or 30)
                {
                    BinaryPrimitives.WriteUInt16BigEndian(record[4..], 0x8000);
                }
                else if (id == 31)
                {
                    BinaryPrimitives.WriteUInt16BigEndian(record[4..], 0x8001);
                }
            }
        }

        var tagRecords = 6 + count * 12;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(tagRecords), checked((ushort)tags.Length));
        original[oldStorage..].CopyTo(data.AsSpan(storage));
        var offset = oldStorageLength;
        for (var index = 0; index < encoded.Length; index++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(tagRecords + 2 + 4 * index), (ushort)encoded[index].Length);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(tagRecords + 4 + 4 * index), (ushort)offset);
            encoded[index].CopyTo(data, storage + offset);
            offset += encoded[index].Length;
        }

        return font.WithTable("name", data);
    }

    private static string[] ReadLanguageTags(SfntFont font)
    {
        var table = font.GetTable("name").Span;
        var count = BinaryPrimitives.ReadUInt16BigEndian(table[2..]);
        var storage = BinaryPrimitives.ReadUInt16BigEndian(table[4..]);
        var tagsOffset = 6 + count * 12;
        var tags = new string[BinaryPrimitives.ReadUInt16BigEndian(table[tagsOffset..])];
        for (var index = 0; index < tags.Length; index++)
        {
            var record = tagsOffset + 2 + index * 4;
            var length = BinaryPrimitives.ReadUInt16BigEndian(table[record..]);
            var offset = BinaryPrimitives.ReadUInt16BigEndian(table[(record + 2)..]);
            tags[index] = Encoding.BigEndianUnicode.GetString(table.Slice(storage + offset, length));
        }

        return tags;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void RefusesRenameWhenARequiredUnicodeNameCannotBeDecoded(ushort nameId)
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));
        var font = AddNameRecord(source, 3, 1, 0x409, nameId, [0xD8, 0x00]);
        var editor = FontEditor.From(font);

        Assert.Throws<NotSupportedException>(() => editor.RenameFamily("New Family"));
    }

    [Fact]
    public void RefusesToRewriteSymbolCmapAsUnicode()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("latin/base.otf")));

        Assert.Throws<NotSupportedException>(() =>
            FontEditor.From(source.WithTable("cmap", CharacterMapTests.SymbolCmap())));
        Assert.Throws<NotSupportedException>(() =>
            FontEditor.From(source.WithTable("cmap", CharacterMapTests.UnicodeAndSymbolCmap())));
    }

    private readonly record struct RawNameRecord(
        ushort PlatformId, ushort EncodingId, ushort LanguageId, ushort NameId, byte[] Data);

    private static RawNameRecord[] ReadRawNameRecords(SfntFont font)
    {
        var table = font.GetTable("name").Span;
        var count = BinaryPrimitives.ReadUInt16BigEndian(table[2..]);
        var storage = BinaryPrimitives.ReadUInt16BigEndian(table[4..]);
        var records = new RawNameRecord[count];
        for (var index = 0; index < count; index++)
        {
            var offset = 6 + index * 12;
            var length = BinaryPrimitives.ReadUInt16BigEndian(table[(offset + 8)..]);
            var stringOffset = BinaryPrimitives.ReadUInt16BigEndian(table[(offset + 10)..]);
            records[index] = new RawNameRecord(
                BinaryPrimitives.ReadUInt16BigEndian(table[offset..]),
                BinaryPrimitives.ReadUInt16BigEndian(table[(offset + 2)..]),
                BinaryPrimitives.ReadUInt16BigEndian(table[(offset + 4)..]),
                BinaryPrimitives.ReadUInt16BigEndian(table[(offset + 6)..]),
                table.Slice(storage + stringOffset, length).ToArray());
        }

        return records;
    }

    private static SfntFont AddNameRecord(
        SfntFont font, ushort platformId, ushort encodingId, ushort languageId, ushort nameId, byte[] data)
    {
        var table = font.GetTable("name").Span;
        var count = BinaryPrimitives.ReadUInt16BigEndian(table[2..]);
        var storage = BinaryPrimitives.ReadUInt16BigEndian(table[4..]);
        var newStorage = 6 + (count + 1) * 12;
        var oldStorageLength = table.Length - storage;
        var result = new byte[newStorage + oldStorageLength + data.Length];
        BinaryPrimitives.WriteUInt16BigEndian(result, 0);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(2), (ushort)(count + 1));
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(4), (ushort)newStorage);
        table.Slice(6, count * 12).CopyTo(result.AsSpan(6));
        var recordOffset = 6 + count * 12;
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(recordOffset), platformId);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(recordOffset + 2), encodingId);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(recordOffset + 4), languageId);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(recordOffset + 6), nameId);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(recordOffset + 8), (ushort)data.Length);
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(recordOffset + 10), (ushort)oldStorageLength);
        table[storage..].CopyTo(result.AsSpan(newStorage));
        data.CopyTo(result, newStorage + oldStorageLength);
        return font.WithTable("name", result);
    }

    private static int ReadPointCount(SfntFont font, int glyphId)
    {
        var glyf = font.GetTable("glyf").Span;
        var loca = font.GetTable("loca").Span;
        var head = font.GetTable("head").Span;
        var longOffsets = BinaryPrimitives.ReadInt16BigEndian(head[50..]) != 0;
        var offset = longOffsets
            ? (int)BinaryPrimitives.ReadUInt32BigEndian(loca[(glyphId * 4)..])
            : BinaryPrimitives.ReadUInt16BigEndian(loca[(glyphId * 2)..]) * 2;
        var next = longOffsets
            ? (int)BinaryPrimitives.ReadUInt32BigEndian(loca[(glyphId * 4 + 4)..])
            : BinaryPrimitives.ReadUInt16BigEndian(loca[(glyphId * 2 + 2)..]) * 2;
        if (next == offset)
        {
            return 0;
        }

        var contours = BinaryPrimitives.ReadInt16BigEndian(glyf[(int)offset..]);
        if (contours <= 0)
        {
            return 0;
        }

        var endPoints = glyf.Slice((int)offset + 10, contours * 2);
        var lastEndPoint = BinaryPrimitives.ReadUInt16BigEndian(endPoints[(contours * 2 - 2)..]);
        return lastEndPoint + 1;
    }

    private static FontEditor CreateFont()
    {
        var editor = FontEditor.Create(1000, "Generated Font", 800, -200);
        var glyphId = editor.AddGlyph(Box(), 600, 0);
        editor.MapCharacter('A', glyphId);
        return editor;
    }

    private static GlyphOutline Box() =>
        new([
            new GlyphContour(new FontPoint(0, 0),
            [
                new LineSegment(new FontPoint(500, 0)),
                new LineSegment(new FontPoint(500, 700)),
                new LineSegment(new FontPoint(0, 700)),
                new LineSegment(new FontPoint(0, 0))
            ])
        ]);

    private static string FixturePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName);

    private readonly record struct GlyphHeader(short XMin, short YMin, short XMax, short YMax);

    private static GlyphHeader? ReadGlyphHeader(SfntFont font, int glyphId)
    {
        var glyf = font.GetTable("glyf").Span;
        var loca = font.GetTable("loca").Span;
        var offset = BinaryPrimitives.ReadUInt32BigEndian(loca[(glyphId * 4)..]);
        var next = BinaryPrimitives.ReadUInt32BigEndian(loca[(glyphId * 4 + 4)..]);
        if (next == offset)
        {
            return null;
        }

        var data = glyf[(int)offset..];
        if (BinaryPrimitives.ReadInt16BigEndian(data) == 0)
        {
            return null;
        }

        return new GlyphHeader(
            BinaryPrimitives.ReadInt16BigEndian(data[2..]),
            BinaryPrimitives.ReadInt16BigEndian(data[4..]),
            BinaryPrimitives.ReadInt16BigEndian(data[6..]),
            BinaryPrimitives.ReadInt16BigEndian(data[8..]));
    }

    private static FontPoint EvaluateCubic(FontPoint start, FontPoint c1, FontPoint c2, FontPoint end, double t)
    {
        var u = 1 - t;
        return new FontPoint(
            u * u * u * start.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * end.X,
            u * u * u * start.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * end.Y);
    }

    private static FontPoint EvaluateQuadratic(FontPoint start, FontPoint control, FontPoint end, double t)
    {
        var u = 1 - t;
        return new FontPoint(
            u * u * start.X + 2 * u * t * control.X + t * t * end.X,
            u * u * start.Y + 2 * u * t * control.Y + t * t * end.Y);
    }

    private static void AssertOutlineEqual(GlyphOutline expected, GlyphOutline actual)
    {
        Assert.Equal(expected.Contours.Count, actual.Contours.Count);
        for (var contourIndex = 0; contourIndex < expected.Contours.Count; contourIndex++)
        {
            Assert.Equal(expected.Contours[contourIndex].Start, actual.Contours[contourIndex].Start);
            Assert.Equal(expected.Contours[contourIndex].Segments, actual.Contours[contourIndex].Segments);
        }
    }

    private static void AssertOutlineTranslated(
        GlyphOutline expected, GlyphOutline actual, double deltaX, double tolerance = 0.02)
    {
        Assert.Equal(expected.Contours.Count, actual.Contours.Count);
        for (var contourIndex = 0; contourIndex < expected.Contours.Count; contourIndex++)
        {
            var expectedContour = expected.Contours[contourIndex];
            var actualContour = actual.Contours[contourIndex];
            Assert.Equal(expectedContour.Start.X + deltaX, actualContour.Start.X, tolerance);
            Assert.Equal(expectedContour.Start.Y, actualContour.Start.Y, tolerance);
            Assert.Equal(expectedContour.Segments.Count, actualContour.Segments.Count);
            for (var segmentIndex = 0; segmentIndex < expectedContour.Segments.Count; segmentIndex++)
            {
                var expectedSegment = expectedContour.Segments[segmentIndex];
                var actualSegment = actualContour.Segments[segmentIndex];
                switch (expectedSegment)
                {
                    case LineSegment line:
                        var actualLine = Assert.IsType<LineSegment>(actualSegment);
                        Assert.Equal(line.End.X + deltaX, actualLine.End.X, tolerance);
                        Assert.Equal(line.End.Y, actualLine.End.Y, tolerance);
                        break;
                    case QuadraticSegment quadratic:
                        var actualQuadratic = Assert.IsType<QuadraticSegment>(actualSegment);
                        Assert.Equal(quadratic.Control.X + deltaX, actualQuadratic.Control.X, tolerance);
                        Assert.Equal(quadratic.Control.Y, actualQuadratic.Control.Y, tolerance);
                        Assert.Equal(quadratic.End.X + deltaX, actualQuadratic.End.X, tolerance);
                        Assert.Equal(quadratic.End.Y, actualQuadratic.End.Y, tolerance);
                        break;
                    case CubicSegment cubic:
                        var actualCubic = Assert.IsType<CubicSegment>(actualSegment);
                        Assert.Equal(cubic.Control1.X + deltaX, actualCubic.Control1.X, tolerance);
                        Assert.Equal(cubic.Control1.Y, actualCubic.Control1.Y, tolerance);
                        Assert.Equal(cubic.Control2.X + deltaX, actualCubic.Control2.X, tolerance);
                        Assert.Equal(cubic.Control2.Y, actualCubic.Control2.Y, tolerance);
                        Assert.Equal(cubic.End.X + deltaX, actualCubic.End.X, tolerance);
                        Assert.Equal(cubic.End.Y, actualCubic.End.Y, tolerance);
                        break;
                    default:
                        throw new NotSupportedException(
                            $"Unsupported outline segment type: {expectedSegment.GetType().Name}.");
                }
            }
        }
    }
}
