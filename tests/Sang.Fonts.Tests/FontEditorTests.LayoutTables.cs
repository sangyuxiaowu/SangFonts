using System.Buffers.Binary;
using System.Text;

namespace Sang.Fonts.Tests;

public sealed partial class FontEditorTests
{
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
    public void PreservesGdefAttachListAndProtectsReferencedGlyphs()
    {
        var source = FontEditor.Create(1000, "Gdef Attach List", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var gdef = GdefWithAttachList(GdefHeader(), (1, [0, 2]));
        var editor = FontEditor.From(source.BuildTrueType().WithTable("GDEF", gdef));

        Assert.Throws<NotSupportedException>(() => editor.ReplaceGlyphOutline(1, Box()));
        Assert.Throws<NotSupportedException>(() => editor.SetGlyphMetrics(1, 601, 0));
        editor.ReplaceGlyphOutline(2, Box());
        editor.SetGlyphMetrics(2, 601, 0);
        Assert.Equal(gdef, editor.BuildTrueType().GetTable("GDEF").ToArray());
        Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCff());
    }

    [Fact]
    public void RejectsMalformedGdefAttachListsAndPointIndices()
    {
        var source = FontEditor.Create(1000, "Gdef Attach Validation", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();

        var invalidPoint = GdefWithAttachList(GdefHeader(), (1, [4]));
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", invalidPoint)));

        var unorderedPoints = GdefWithAttachList(GdefHeader(), (1, [2, 1]));
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", unorderedPoints)));

        var invalidGlyph = GdefWithAttachList(GdefHeader(), (2, [0]));
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", invalidGlyph)));

        var invalidOffset = GdefWithAttachList(GdefHeader(), (1, [0]));
        BinaryPrimitives.WriteUInt16BigEndian(invalidOffset.AsSpan(6), 11);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", invalidOffset)));

        var invalidCoverageOffset = GdefWithAttachList(GdefHeader(), (1, [0]));
        var attachList = BinaryPrimitives.ReadUInt16BigEndian(invalidCoverageOffset.AsSpan(6));
        BinaryPrimitives.WriteUInt16BigEndian(invalidCoverageOffset.AsSpan(attachList), 2);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", invalidCoverageOffset)));

        var invalidAttachPointOffset = GdefWithAttachList(GdefHeader(), (1, [0]));
        attachList = BinaryPrimitives.ReadUInt16BigEndian(invalidAttachPointOffset.AsSpan(6));
        BinaryPrimitives.WriteUInt16BigEndian(invalidAttachPointOffset.AsSpan(attachList + 4), 4);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", invalidAttachPointOffset)));

        var mismatchedCount = GdefWithAttachList(GdefHeader(), (1, [0]));
        attachList = BinaryPrimitives.ReadUInt16BigEndian(mismatchedCount.AsSpan(6));
        BinaryPrimitives.WriteUInt16BigEndian(mismatchedCount.AsSpan(attachList + 2), 2);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", mismatchedCount)));

        var cffFont = source.BuildOpenTypeCff();
        var validPoint = GdefWithAttachList(GdefHeader(), (1, [0]));
        Assert.Throws<NotSupportedException>(() => FontEditor.From(cffFont.WithTable("GDEF", validPoint)));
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
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GDEF", gdef)));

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
        BinaryPrimitives.WriteUInt16BigEndian(gpos.AsSpan(18), 3);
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
    [InlineData(4, 1, false)]
    [InlineData(4, 2, false)]
    [InlineData(4, 3, false)]
    [InlineData(5, 1, false)]
    [InlineData(5, 2, false)]
    [InlineData(5, 3, false)]
    [InlineData(6, 1, false)]
    [InlineData(6, 2, false)]
    [InlineData(6, 3, false)]
    [InlineData(4, 3, true)]
    [InlineData(5, 3, true)]
    [InlineData(6, 3, true)]
    public void PreservesGposMarkAttachmentsAndProtectsPointAnchors(
        int lookupType, int anchorFormat, bool extension)
    {
        var source = FontEditor.Create(1000, "Gpos Mark Attachments", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var gpos = MarkAttachmentPositioning(lookupType, anchorFormat);
        if (extension)
        {
            gpos = WrapGposExtension(gpos, lookupType);
        }

        var editor = FontEditor.From(source.BuildTrueType().WithTable("GPOS", gpos));

        Assert.Equal(gpos, editor.BuildTrueType().GetTable("GPOS").ToArray());
        Assert.Throws<NotSupportedException>(() => editor.ReplaceGlyphOutline(1, Box()));
        Assert.Throws<NotSupportedException>(() => editor.ReplaceGlyphOutline(2, Box()));
        Assert.Throws<NotSupportedException>(() => editor.SetGlyphMetrics(1, 601, 0));
        editor.ReplaceGlyphOutline(3, Box());
        editor.SetGlyphMetrics(3, 601, 0);
        if (anchorFormat == 2)
        {
            Assert.Throws<NotSupportedException>(() => editor.BuildOpenTypeCff());
        }
        else
        {
            Assert.Equal(gpos, editor.BuildOpenTypeCff().GetTable("GPOS").ToArray());
        }
    }

    [Fact]
    public void ValidatesGposAnchorFormat3DeviceTables()
    {
        var source = FontEditor.Create(1000, "Gpos Anchor Devices", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();
        var gpos = MarkAttachmentPositioning(4, 3, hasDevice: true);

        Assert.Equal(gpos, FontEditor.From(font.WithTable("GPOS", gpos))
            .BuildTrueType().GetTable("GPOS").ToArray());

        var invalidDevice = (byte[])gpos.Clone();
        BinaryPrimitives.WriteUInt16BigEndian(invalidDevice.AsSpan(70), 4);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GPOS", invalidDevice)));
    }

    [Fact]
    public void RejectsMalformedGposMarkAttachmentsAndOutOfRangeAnchorPoints()
    {
        var source = FontEditor.Create(1000, "Gpos Mark Validation", 800, -200);
        source.AddGlyph(Box(), 600, 0);
        source.AddGlyph(Box(), 600, 0);
        var font = source.BuildTrueType();

        var invalidClass = MarkAttachmentPositioning(4, 1);
        BinaryPrimitives.WriteUInt16BigEndian(invalidClass.AsSpan(52), 1);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", invalidClass)));

        var invalidAnchor = MarkAttachmentPositioning(5, 3);
        BinaryPrimitives.WriteUInt16BigEndian(invalidAnchor.AsSpan(56), 4);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(font.WithTable("GPOS", invalidAnchor)));

        var invalidPoint = MarkAttachmentPositioning(6, 2, pointIndex: 4);
        Assert.Throws<InvalidDataException>(() => FontEditor.From(font.WithTable("GPOS", invalidPoint)));

        var cffFont = source.BuildOpenTypeCff();
        var pointAnchor = MarkAttachmentPositioning(4, 2);
        Assert.Throws<NotSupportedException>(() => FontEditor.From(cffFont.WithTable("GPOS", pointAnchor)));
    }

    [Fact]
    public void PreservesRealDevanagariMarkPositioning()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("gpos/NotoSansDevanagari-Regular.ttf")));
        var gpos = source.GetTable("GPOS").ToArray();
        var editor = FontEditor.From(source);

        Assert.Equal(gpos, editor.BuildTrueType().GetTable("GPOS").ToArray());
        Assert.Equal(gpos, editor.BuildOpenTypeCff().GetTable("GPOS").ToArray());
    }

    [Fact]
    public void ValidatesGdefAttachListPointOnRealTrueTypeOutlines()
    {
        var source = SfntFont.Read(File.ReadAllBytes(FixturePath("gpos/NotoSansDevanagari-Regular.ttf")));
        const ushort glyphId = 5;
        var reader = new TrueTypeGlyphReader(source);
        Assert.NotEmpty(reader.ReadGlyph(glyphId).Contours);
        var gdef = GdefWithAttachList(source.GetTable("GDEF").ToArray(), (glyphId, [0]));
        var editor = FontEditor.From(source.WithTable("GDEF", gdef));

        Assert.Equal(gdef, editor.BuildTrueType().GetTable("GDEF").ToArray());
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
        BinaryPrimitives.WriteUInt16BigEndian(gpos.AsSpan(18), 3);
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

    private static byte[] MarkAttachmentPositioning(
        int lookupType, int anchorFormat, int pointIndex = 0, bool hasDevice = false)
    {
        if (lookupType is not (4 or 5 or 6))
        {
            throw new ArgumentOutOfRangeException(nameof(lookupType));
        }

        if (anchorFormat is not (1 or 2 or 3))
        {
            throw new ArgumentOutOfRangeException(nameof(anchorFormat));
        }

        var data = new List<byte>(new byte[26]);
        data[1] = 1;
        WriteU16(data, 4, 10);
        WriteU16(data, 6, 12);
        WriteU16(data, 8, 14);
        WriteU16(data, 14, 1);
        WriteU16(data, 16, 4);
        WriteU16(data, 18, (ushort)lookupType);
        WriteU16(data, 22, 1);
        WriteU16(data, 24, 8);

        const int subtable = 26;
        data.AddRange(new byte[12]);
        WriteU16(data, subtable, 1);
        WriteU16(data, subtable + 6, 1);

        WriteU16(data, subtable + 2, (ushort)(data.Count - subtable));
        AppendCoverage(data, 1);
        WriteU16(data, subtable + 4, (ushort)(data.Count - subtable));
        AppendCoverage(data, 2);

        WriteU16(data, subtable + 8, (ushort)(data.Count - subtable));
        AppendU16(data, 1);
        AppendU16(data, 0);
        AppendU16(data, 6);
        AppendAnchor(data, anchorFormat, pointIndex, hasDevice);

        WriteU16(data, subtable + 10, (ushort)(data.Count - subtable));
        var targetArray = data.Count;
        AppendU16(data, 1);
        AppendU16(data, 4);
        if (lookupType == 5)
        {
            var attachment = data.Count;
            AppendU16(data, 1);
            AppendU16(data, 4);
            AppendAnchor(data, anchorFormat, pointIndex, hasDevice);
            WriteU16(data, targetArray + 2, (ushort)(attachment - targetArray));
        }
        else
        {
            AppendAnchor(data, anchorFormat, pointIndex, hasDevice);
        }

        return data.ToArray();
    }

    private static byte[] WrapGposExtension(byte[] gpos, int lookupType)
    {
        var data = new byte[gpos.Length + 8];
        gpos.AsSpan(0, 26).CopyTo(data);
        gpos.AsSpan(26).CopyTo(data.AsSpan(34));
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(18), 9);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(26), 1);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(28), (ushort)lookupType);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(30), 8);
        return data;
    }

    private static void AppendCoverage(List<byte> data, ushort glyphId)
    {
        AppendU16(data, 1);
        AppendU16(data, 1);
        AppendU16(data, glyphId);
    }

    private static void AppendAnchor(List<byte> data, int format, int pointIndex, bool hasDevice)
    {
        AppendU16(data, (ushort)format);
        AppendU16(data, 100);
        AppendU16(data, 200);
        if (format == 2)
        {
            AppendU16(data, (ushort)pointIndex);
        }
        else if (format == 3)
        {
            AppendU16(data, hasDevice ? (ushort)10 : (ushort)0);
            AppendU16(data, hasDevice ? (ushort)10 : (ushort)0);
            if (hasDevice)
            {
                AppendU16(data, 12);
                AppendU16(data, 12);
                AppendU16(data, 1);
                AppendU16(data, 0);
            }
        }

    }

    private static byte[] GdefHeader()
    {
        var data = new byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(data, 0x00010000);
        return data;
    }

    private static byte[] GdefWithAttachList(
        byte[] baseTable, params (ushort GlyphId, ushort[] PointIndices)[] glyphs)
    {
        if (baseTable.Length < 12 || BinaryPrimitives.ReadUInt16BigEndian(baseTable.AsSpan(6)) != 0)
        {
            throw new ArgumentException("The GDEF base table must have an unused AttachList offset.", nameof(baseTable));
        }

        var data = new List<byte>(baseTable);
        if ((data.Count & 1) != 0)
        {
            data.Add(0);
        }

        var attachListOffset = checked((ushort)data.Count);
        var attachList = new List<byte>(new byte[4 + glyphs.Length * 2]);
        WriteU16(attachList, 0, checked((ushort)(attachList.Count)));
        WriteU16(attachList, 2, checked((ushort)glyphs.Length));
        AppendU16(attachList, 1);
        AppendU16(attachList, checked((ushort)glyphs.Length));
        var previousGlyph = -1;
        foreach (var (glyphId, pointIndices) in glyphs)
        {
            if (glyphId <= previousGlyph)
            {
                throw new ArgumentException("The GDEF coverage glyphs must be strictly increasing.", nameof(glyphs));
            }

            AppendU16(attachList, glyphId);
            previousGlyph = glyphId;
        }

        for (var index = 0; index < glyphs.Length; index++)
        {
            WriteU16(attachList, 4 + index * 2, checked((ushort)attachList.Count));
            var pointIndices = glyphs[index].PointIndices;
            AppendU16(attachList, checked((ushort)pointIndices.Length));
            foreach (var pointIndex in pointIndices)
            {
                AppendU16(attachList, pointIndex);
            }
        }

        data.AddRange(attachList);
        var result = data.ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(6), attachListOffset);
        return result;
    }

    private static void AppendU16(List<byte> data, ushort value)
    {
        data.Add((byte)(value >> 8));
        data.Add((byte)value);
    }

    private static void WriteU16(List<byte> data, int offset, ushort value)
    {
        data[offset] = (byte)(value >> 8);
        data[offset + 1] = (byte)value;
    }

    private static byte[] SyntheticGsub() => Convert.FromHexString(
        "00010000000A001E002C000144464C540008000400000000FFFF000100000001" +
        "73616C740008000000010000000100040001000000010008000100060001000100010022");

}
