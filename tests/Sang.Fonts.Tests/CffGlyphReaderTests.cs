using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Sang.Fonts.Tests;

public sealed class CffGlyphReaderTests
{
    [Fact]
    public void ReadsCffCubicContoursFromProjectFont()
    {
        var reader = new CffGlyphReader(LoadFont());

        var glyph = reader.ReadGlyph(1);

        Assert.Equal(30, reader.GlyphCount);
        Assert.NotEmpty(glyph.Contours);
        var contour = glyph.Contours[0];
        Assert.Equal(new FontPoint(341, 41), contour.Start);
        Assert.Equal(
            new CubicSegment(new FontPoint(421, 74), new FontPoint(512, 176), new FontPoint(557, 281)),
            contour.Segments[0]);
        Assert.Equal(contour.Start, contour.Segments[^1].End);
        Assert.Empty(reader.ReadGlyph(0).Contours);
    }

    [Theory]
    [InlineData("latin/fixture-cff.otf")]
    [InlineData("latin/base.otf")]
    public void ReadsDeclaredWidthsAndMatchesHorizontalMetrics(string fileName)
    {
        var font = SfntFont.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName)));
        var metrics = FontMetrics.Read(font);
        var reader = new CffGlyphReader(font);

        for (var glyphId = 0; glyphId < reader.GlyphCount; glyphId++)
        {
            Assert.Equal(
                (double)metrics.GetGlyphMetrics(glyphId).AdvanceWidth,
                reader.ReadGlyph(glyphId).DeclaredWidth);
        }
    }

    [Fact]
    public void RejectsDeclaredWidthThatDiffersFromHorizontalMetrics()
    {
        var font = LoadFont();
        var hmtx = font.GetTable("hmtx").ToArray();
        var originalAdvance = BinaryPrimitives.ReadUInt16BigEndian(hmtx.AsSpan(4));
        BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(4), checked((ushort)(originalAdvance + 1)));
        var reader = new CffGlyphReader(font.WithTable("hmtx", hmtx));

        Assert.Throws<InvalidDataException>(() => reader.ReadGlyph(1));
    }

    [Fact]
    public void ReadsDefaultAndNominalWidthsFromPrivateDictionary()
    {
        var defaultWidthReader = new CffGlyphReader(FontWithPrivateWidths([14], 600, 100, 600));
        var explicitWidthReader = new CffGlyphReader(
            FontWithPrivateWidths([248, 136, 14], 600, 100, 600));

        Assert.Equal(600, defaultWidthReader.ReadGlyph(0).DeclaredWidth);
        Assert.Equal(600, explicitWidthReader.ReadGlyph(0).DeclaredWidth);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExecutesLocalAndGlobalSubroutines(bool global)
    {
        var charString = new byte[] { 248, 236, 139, 139, 21, 149, 139, 32, global ? (byte)29 : (byte)10, 14 };
        var subroutine = new byte[] { 5, 11 };
        var font = FontWithPrivateWidths(
            charString, 0, 0, 600,
            localSubroutines: global ? [] : [subroutine],
            globalSubroutines: global ? [subroutine] : []);
        var contour = Assert.Single(new CffGlyphReader(font).ReadGlyph(0).Contours);

        Assert.Equal(new LineSegment(new FontPoint(10, 0)), contour.Segments[0]);
    }

    [Fact]
    public void RejectsSubroutineIndexOutsideIndexAndExcessiveRecursion()
    {
        var invalidIndex = new CffGlyphReader(FontWithPrivateWidths(
            [248, 236, 139, 139, 21, 33, 10, 14], 0, 0, 600, localSubroutines: [[11]]));
        var recursive = new CffGlyphReader(FontWithPrivateWidths(
            [248, 236, 139, 139, 21, 32, 10, 14], 0, 0, 600,
            localSubroutines: [[32, 10, 11]]));

        Assert.Throws<InvalidDataException>(() => invalidIndex.ReadGlyph(0));
        Assert.Throws<InvalidDataException>(() => recursive.ReadGlyph(0));
    }

    [Fact]
    public void RejectsExcessiveSubroutineWorkWithoutDrawing()
    {
        const int levels = 8;
        var subroutines = new byte[levels][];
        for (var level = 0; level < levels; level++)
        {
            subroutines[level] = level == levels - 1
                ? [11]
                : Enumerable.Repeat(new byte[] { (byte)(33 + level), 10 }, 8)
                    .SelectMany(bytes => bytes).Append((byte)11).ToArray();
        }

        var reader = new CffGlyphReader(FontWithPrivateWidths(
            [32, 10, 14], 600, 0, 600, localSubroutines: subroutines));
        Assert.Throws<NotSupportedException>(() => reader.ReadGlyph(0));
    }

    [Fact]
    public void Type2WorkLimitIsPerGlyphAndIncludesSubroutines()
    {
        var subroutines = new byte[7][];
        subroutines[0] = [11];
        for (var level = 1; level < subroutines.Length; level++)
        {
            subroutines[level] = Enumerable.Repeat(new byte[] { (byte)(31 + level), 10 }, 8)
                .SelectMany(bytes => bytes).Append((byte)11).ToArray();
        }

        var calls = new List<byte>();
        foreach (var (level, count) in new[] { (6, 1), (4, 7), (3, 1), (2, 5), (1, 2), (0, 5) })
        {
            for (var index = 0; index < count; index++)
            {
                calls.Add((byte)(32 + level));
                calls.Add(10);
            }
        }

        var atLimit = new CffGlyphReader(FontWithPrivateWidths(
            [.. calls, 14], 600, 0, 600, localSubroutines: subroutines));
        var overLimit = new CffGlyphReader(FontWithPrivateWidths(
            [.. calls, 32, 10, 14], 600, 0, 600, localSubroutines: subroutines));

        Assert.Empty(atLimit.ReadGlyph(0).Contours);
        Assert.Empty(atLimit.ReadGlyph(0).Contours);
        Assert.Throws<NotSupportedException>(() => overLimit.ReadGlyph(0));
    }

    [Fact]
    public void ReadsEveryType2FlexOperator()
    {
        Assert.Equal(new FontPoint(250, 0), ReadFlex(34, [10, 20, 30, 40, 50, 60, 70]));
        Assert.Equal(new FontPoint(36, 42), ReadFlex(35, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13]));
        Assert.Equal(new FontPoint(31, 0), ReadFlex(36, [1, 2, 3, 4, 5, 6, 7, 8, 9]));
        Assert.Equal(new FontPoint(0, 41), ReadFlex(37, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11]));
    }

    [Fact]
    public void RejectsMalformedSubroutineCallInsteadOfReturningIncompleteOutline()
    {
        var font = LoadFont();
        var encoded = CffCharStrings.Read(font).GetCharString(1).Span;
        var cff = font.GetTable("CFF ").ToArray();
        var offset = cff.AsSpan().IndexOf(encoded);
        Assert.True(offset >= 0);
        cff[offset] = 10;

        var reader = new CffGlyphReader(font.WithTable("CFF ", cff));

        Assert.Throws<InvalidDataException>(() => reader.ReadGlyph(1));
    }

    [Fact]
    public void RejectsTruncatedType2Operand()
    {
        var font = LoadFont();
        var encoded = CffCharStrings.Read(font).GetCharString(0).Span;
        var cff = font.GetTable("CFF ").ToArray();
        var offset = cff.AsSpan().IndexOf(encoded);
        Assert.True(offset >= 0);
        cff[offset] = 139;
        cff[offset + 1] = 139;
        cff[offset + 2] = 28;

        var reader = new CffGlyphReader(font.WithTable("CFF ", cff));

        Assert.Throws<InvalidDataException>(() => reader.ReadGlyph(0));
    }

    [Fact]
    public void RejectsLargeMalformedCharStringWithoutCopyingItOnEachRead()
    {
        var encoded = new byte[1024 * 1024];
        encoded[0] = 14;
        var reader = new CffGlyphReader(FontWithCharString(encoded));

        Assert.Throws<InvalidDataException>(() => reader.ReadGlyph(0));
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidDataException>(() => reader.ReadGlyph(0));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 64 * 1024, $"Reading the invalid glyph allocated {allocated} bytes.");
    }

    [Fact]
    public void OverlappingIndexesShareOnePrivateCffSnapshot()
    {
        var source = LoadFont();
        var charString = new byte[2 * 1024 * 1024];
        charString[0] = 14;
        var nameIndex = OneEntryIndex([(byte)'x']);
        var privateDict = new byte[] { 141, 19 };
        const int topDictLength = 17;
        var topIndexLength = OneEntryIndex(new byte[topDictLength]).Length;
        var privateOffset = 4 + nameIndex.Length + topIndexLength + 4;
        var charStringsOffset = privateOffset + privateDict.Length;
        var top = new byte[topDictLength];
        top[0] = 29;
        BinaryPrimitives.WriteInt32BigEndian(top.AsSpan(1), charStringsOffset);
        top[5] = 17;
        top[6] = 29;
        BinaryPrimitives.WriteInt32BigEndian(top.AsSpan(7), privateDict.Length);
        top[11] = 29;
        BinaryPrimitives.WriteInt32BigEndian(top.AsSpan(12), privateOffset);
        top[16] = 18;
        var cff = new byte[] { 1, 0, 4, 4 }.Concat(nameIndex).Concat(OneEntryIndex(top))
            .Concat(new byte[] { 0, 0, 0, 0 }).Concat(privateDict).Concat(OneEntryIndex(charString)).ToArray();
        var maxp = source.GetTable("maxp").ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4), 1);
        var font = source.WithTable("maxp", maxp).WithTable("CFF ", cff);
        _ = CffCharStrings.Read(font);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var strings = CffCharStrings.Read(font);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < cff.Length + 256 * 1024,
            $"Reading overlapping indexes allocated {allocated} bytes for a {cff.Length}-byte table.");
        var table = MemoryMarshal.AsMemory(font.GetTable("CFF "));
        table.Span[charStringsOffset + 9] = 0;
        Assert.Equal(14, strings.GetCharString(0).Span[0]);
    }

    [Fact]
    public void ReadsHintsAndMaskWithoutTreatingMaskBytesAsOperators()
    {
        var font = FontWithCharString(
            [248, 236, 139, 149, 1, 19, 0x80, 149, 159, 21, 169, 139, 5, 14]);
        var reader = new CffGlyphReader(font);

        var contour = Assert.Single(reader.ReadGlyph(0).Contours);

        Assert.Equal(new FontPoint(10, 20), contour.Start);
        Assert.Equal(new LineSegment(new FontPoint(40, 20)), contour.Segments[0]);
        Assert.Equal(new LineSegment(contour.Start), contour.Segments[1]);
    }

    [Fact]
    public void FontEditorRejectsCffHintOperatorsForEveryTablePolicy()
    {
        var source = FontEditor.Create(1000, "CFF Hints", 800, -200).BuildOpenTypeCff();
        var font = FontWithCharString(
            [248, 236, 139, 149, 1, 19, 0x80, 149, 159, 21, 169, 139, 5, 14],
            source);

        Assert.Throws<NotSupportedException>(() => FontEditor.From(font));
        foreach (var policy in Enum.GetValues<FontEditorTablePolicy>())
        {
            Assert.Throws<NotSupportedException>(() => FontEditor.FromWithTablePolicy(font, policy));
        }
    }

    [Theory]
    [InlineData(7)]
    [InlineData(30)]
    public void RejectsFontsWithUnsupportedTopDictionaryFeatures(byte escapedOperator)
    {
        var font = LoadFont();
        var cff = new byte[]
        {
            1, 0, 4, 4,
            0, 1, 1, 1, 2, (byte)'x',
            0, 1, 1, 1, 8,
            139, 139, 139, 12, escapedOperator, 165, 17,
            0, 0,
            0, 0,
            0, 1, 1, 1, 2, 14
        };
        var maxp = font.GetTable("maxp").ToArray();
        maxp[4] = 0;
        maxp[5] = 1;
        var unsupported = font.WithTable("CFF ", cff).WithTable("maxp", maxp);

        Assert.Equal(1, CffCharStrings.Read(unsupported).GlyphCount);
        Assert.Throws<NotSupportedException>(() => new CffGlyphReader(unsupported));
    }

    private static SfntFont FontWithCharString(byte[] charString, SfntFont? sourceFont = null)
        => FontWithPrivateWidths(charString, 0, 0, 600, sourceFont: sourceFont);

    private static SfntFont FontWithPrivateWidths(
        byte[] charString, int defaultWidthX, int nominalWidthX, ushort advanceWidth,
        byte[][]? localSubroutines = null, byte[][]? globalSubroutines = null, SfntFont? sourceFont = null)
    {
        var font = sourceFont ?? LoadFont();
        var nameIndex = OneEntryIndex([(byte)'x']);
        var stringIndex = new byte[] { 0, 0 };
        var globalSubrIndex = BuildIndex(globalSubroutines ?? []);
        var charStringsIndex = OneEntryIndex(charString);
        var privateDict = new List<byte>();
        AddDictInteger(privateDict, defaultWidthX);
        privateDict.Add(20);
        AddDictInteger(privateDict, nominalWidthX);
        privateDict.Add(21);
        var localSubroutinesIndex = BuildIndex(localSubroutines ?? []);
        if (localSubroutines is { Length: > 0 })
        {
            var subrsOffset = privateDict.Count + 2;
            AddDictInteger(privateDict, subrsOffset);
            privateDict.Add(19);
        }

        var charStringsOffset = 0;
        var privateOffset = 0;
        byte[] topDictIndex = [];
        for (var iteration = 0; iteration < 3; iteration++)
        {
            var topDict = new List<byte>();
            AddDictInteger(topDict, charStringsOffset);
            topDict.Add(17);
            AddDictInteger(topDict, privateDict.Count);
            AddDictInteger(topDict, privateOffset);
            topDict.Add(18);
            topDictIndex = OneEntryIndex(topDict.ToArray());
            charStringsOffset = 4 + nameIndex.Length + topDictIndex.Length +
                stringIndex.Length + globalSubrIndex.Length;
            privateOffset = charStringsOffset + charStringsIndex.Length;
        }

        var cff = new byte[] { 1, 0, 4, 4 }
            .Concat(nameIndex)
            .Concat(topDictIndex)
            .Concat(stringIndex)
            .Concat(globalSubrIndex)
            .Concat(charStringsIndex)
            .Concat(privateDict)
            .Concat(localSubroutinesIndex)
            .ToArray();
        var maxp = font.GetTable("maxp").ToArray();
        maxp[4] = 0;
        maxp[5] = 1;
        var hhea = font.GetTable("hhea").ToArray();
        hhea[34] = 0;
        hhea[35] = 1;
        var hmtx = font.GetTable("hmtx").Span[..4].ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(hmtx, advanceWidth);
        return font.WithTable("CFF ", cff)
            .WithTable("maxp", maxp)
            .WithTable("hhea", hhea)
            .WithTable("hmtx", hmtx);
    }

    private static byte[] OneEntryIndex(byte[] value)
    {
        var lastOffset = checked(value.Length + 1);
        var size = lastOffset <= byte.MaxValue ? 1 : lastOffset <= ushort.MaxValue ? 2 : 3;
        var result = new byte[3 + size * 2 + value.Length];
        result[1] = 1;
        result[2] = (byte)size;
        result[2 + size] = 1;
        for (var index = 0; index < size; index++)
        {
            result[3 + size + index] = (byte)(lastOffset >> (8 * (size - index - 1)));
        }

        value.CopyTo(result, 3 + size * 2);
        return result;
    }

    private static byte[] BuildIndex(byte[][] values)
    {
        if (values.Length == 0)
        {
            return [0, 0];
        }

        var totalLength = values.Sum(value => value.Length);
        var result = new byte[2 + 1 + (values.Length + 1) + totalLength];
        BinaryPrimitives.WriteUInt16BigEndian(result, (ushort)values.Length);
        result[2] = 1;
        var offset = 1;
        var dataOffset = 3 + values.Length + 1;
        for (var index = 0; index < values.Length; index++)
        {
            result[3 + index] = checked((byte)offset);
            values[index].CopyTo(result, dataOffset);
            dataOffset += values[index].Length;
            offset += values[index].Length;
        }

        result[3 + values.Length] = checked((byte)offset);
        return result;
    }

    private static FontPoint ReadFlex(byte op, int[] operands)
    {
        var charString = new List<byte> { 248, 236, 139, 139, 21 };
        foreach (var value in operands)
        {
            AddType2Integer(charString, value);
        }

        charString.AddRange([12, op, 14]);
        var outline = new CffGlyphReader(FontWithPrivateWidths(charString.ToArray(), 0, 0, 600))
            .ReadGlyph(0);
        Assert.Equal(2, outline.Contours[0].Segments.Count(segment => segment is CubicSegment));
        return outline.Contours[0].Segments.OfType<CubicSegment>().Last().End;
    }

    private static void AddType2Integer(List<byte> output, int value)
    {
        if (value is >= -107 and <= 107)
        {
            output.Add((byte)(value + 139));
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }
    }

    private static void AddDictInteger(List<byte> output, int value)
    {
        if (value is >= -107 and <= 107)
        {
            output.Add((byte)(value + 139));
        }
        else if (value is >= 108 and <= 1131)
        {
            var adjusted = value - 108;
            output.Add((byte)(247 + adjusted / 256));
            output.Add((byte)(adjusted % 256));
        }
        else if (value is >= -1131 and <= -108)
        {
            var adjusted = -value - 108;
            output.Add((byte)(251 + adjusted / 256));
            output.Add((byte)(adjusted % 256));
        }
        else
        {
            output.Add(28);
            output.Add((byte)(value >> 8));
            output.Add((byte)value);
        }
    }

    private static SfntFont LoadFont() =>
        SfntFont.Read(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "latin", "fixture-cff.otf")));
}
