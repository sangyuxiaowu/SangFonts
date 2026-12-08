using System.Buffers.Binary;

namespace Sang.Fonts.Tests;

public sealed class CharacterMapTests
{
    [Theory]
    [InlineData("latin/fixture-cff.otf", 0x41, 3)]
    [InlineData("latin/base.ttf", 0x20, 1)]
    public void ReadsUnicodeMappingsFromRealFonts(string fileName, int codePoint, ushort glyphId)
    {
        var font = SfntFont.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName)));

        var map = CharacterMap.Read(font);

        Assert.True(map.TryGetGlyphId(codePoint, out var actual));
        Assert.Equal(glyphId, actual);
        Assert.False(map.TryGetGlyphId(0x10FFFF, out _));
    }

    [Fact]
    public void ReadsSupplementaryCharactersFromFormat12()
    {
        var map = CharacterMap.Read(FontWithCmap(Format12()));

        Assert.True(map.TryGetGlyphId(0x41, out var bmp));
        Assert.Equal((ushort)3, bmp);
        Assert.True(map.TryGetGlyphId(0x1F601, out var supplementary));
        Assert.Equal((ushort)11, supplementary);
        Assert.Throws<ArgumentOutOfRangeException>(() => map.TryGetGlyphId(0xD800, out _));
        Assert.Equal(3, map.Mappings.Count);
        Assert.Equal(
            new[]
            {
                new KeyValuePair<int, ushort>(0x41, 3),
                new KeyValuePair<int, ushort>(0x1F600, 10),
                new KeyValuePair<int, ushort>(0x1F601, 11)
            },
            map.Mappings.ToArray());
        Assert.Equal((ushort)3, map.Mappings[0x41]);
        Assert.False(map.Mappings.TryGetValue(0x42, out _));
    }

    [Fact]
    public void ReadsConstantGlyphGroupsFromFormat13()
    {
        var format13 = Format12();
        Write16(format13, 12, 13);

        var map = CharacterMap.Read(FontWithCmap(format13));

        Assert.True(map.TryGetGlyphId(0x41, out var bmp));
        Assert.Equal((ushort)3, bmp);
        Assert.True(map.TryGetGlyphId(0x1F601, out var supplementary));
        Assert.Equal((ushort)10, supplementary);
        Assert.Equal(3, map.Mappings.Count);
    }

    [Fact]
    public void ReadsFormat4GlyphArrayAndAppliesDelta()
    {
        var map = CharacterMap.Read(FontWithCmap(Format4()));

        Assert.True(map.TryGetGlyphId(0x41, out var first));
        Assert.Equal((ushort)6, first);
        Assert.False(map.TryGetGlyphId(0x42, out _));
        Assert.True(map.TryGetGlyphId(0x43, out var last));
        Assert.Equal((ushort)8, last);
    }

    [Fact]
    public void ReadsSymbolMappingsWithoutInventingUnicodeAliases()
    {
        var map = CharacterMap.Read(FontWithCmap(SymbolCmap()));

        Assert.True(map.IsSymbol);
        Assert.True(map.TryGetGlyphId(0xF041, out var glyph));
        Assert.Equal((ushort)6, glyph);
        Assert.False(map.TryGetGlyphId(0x41, out _));
        Assert.Equal(new[] { 0xF041, 0xF043 }, map.Mappings.Keys.ToArray());
    }

    [Fact]
    public void PrefersUnicodeToSymbolRegardlessOfRecordOrder()
    {
        var map = CharacterMap.Read(FontWithCmap(UnicodeAndSymbolCmap()));

        Assert.False(map.IsSymbol);
        Assert.True(map.TryGetGlyphId(0x41, out var glyph));
        Assert.Equal((ushort)3, glyph);
    }

    internal static byte[] UnicodeAndSymbolCmap()
    {
        var symbol = SymbolCmap();
        var unicode = Format12();
        var cmap = new byte[20 + symbol.Length - 12 + unicode.Length - 12];
        Write16(cmap, 2, 2);
        Write16(cmap, 4, 3);
        Write16(cmap, 6, 0);
        Write32(cmap, 8, 20);
        Write16(cmap, 12, 3);
        Write16(cmap, 14, 10);
        Write32(cmap, 16, (uint)(20 + symbol.Length - 12));
        symbol.AsSpan(12).CopyTo(cmap.AsSpan(20));
        unicode.AsSpan(12).CopyTo(cmap.AsSpan(20 + symbol.Length - 12));
        return cmap;
    }

    [Fact]
    public void RejectsTruncatedAndUnsupportedUnicodeSubtables()
    {
        var truncated = Format12();
        BinaryPrimitives.WriteUInt32BigEndian(truncated.AsSpan(16), 1000);
        Assert.Throws<InvalidDataException>(() => CharacterMap.Read(FontWithCmap(truncated)));

        var unsupported = Format12();
        BinaryPrimitives.WriteUInt16BigEndian(unsupported.AsSpan(12), 10);
        Assert.Throws<NotSupportedException>(() => CharacterMap.Read(FontWithCmap(unsupported)));
    }

    [Fact]
    public void RejectsOutOfBoundsFormat4GlyphArray()
    {
        var malformed = Format4();
        BinaryPrimitives.WriteUInt16BigEndian(malformed.AsSpan(12 + 28), 0xFFFE);

        Assert.Throws<InvalidDataException>(() => CharacterMap.Read(FontWithCmap(malformed)));
    }

    [Fact]
    public void ReadsAFormat4CoveringTheEntireBmpWithoutEnumeratingIntoStorage()
    {
        var cmap = new byte[44];
        Write16(cmap, 2, 1);
        Write16(cmap, 4, 3);
        Write16(cmap, 6, 1);
        Write32(cmap, 8, 12);
        Write16(cmap, 12, 4);
        Write16(cmap, 14, 32);
        Write16(cmap, 18, 4);
        Write16(cmap, 26, 0xFFFE);
        Write16(cmap, 28, 0xFFFF);
        Write16(cmap, 34, 0xFFFF);
        Write16(cmap, 36, 1);
        Write16(cmap, 38, 1);

        var map = CharacterMap.Read(FontWithCmap(cmap));

        Assert.Equal(63487, map.Mappings.Count);
        Assert.True(map.TryGetGlyphId(0xFFFE, out var glyph));
        Assert.Equal(ushort.MaxValue, glyph);
        Assert.False(map.TryGetGlyphId(0xFFFF, out _));
    }

    private static SfntFont FontWithCmap(byte[] cmap) =>
        SfntFont.Create(SfntContainerKind.TrueType, [new FontTable("cmap", cmap)]);

    private static byte[] Format12()
    {
        var table = new byte[12 + 16 + 2 * 12];
        Write16(table, 2, 1);
        Write16(table, 4, 3);
        Write16(table, 6, 10);
        Write32(table, 8, 12);
        Write16(table, 12, 12);
        Write32(table, 16, 40);
        Write32(table, 24, 2);
        Write32(table, 28, 0x41);
        Write32(table, 32, 0x41);
        Write32(table, 36, 3);
        Write32(table, 40, 0x1F600);
        Write32(table, 44, 0x1F601);
        Write32(table, 48, 10);
        return table;
    }

    private static byte[] Format4()
    {
        var table = new byte[12 + 38];
        Write16(table, 2, 1);
        Write16(table, 4, 3);
        Write16(table, 6, 1);
        Write32(table, 8, 12);
        const int baseOffset = 12;
        Write16(table, baseOffset, 4);
        Write16(table, baseOffset + 2, 38);
        Write16(table, baseOffset + 6, 4);
        Write16(table, baseOffset + 14, 0x43);
        Write16(table, baseOffset + 16, 0xFFFF);
        Write16(table, baseOffset + 20, 0x41);
        Write16(table, baseOffset + 22, 0xFFFF);
        Write16(table, baseOffset + 24, 1);
        Write16(table, baseOffset + 26, 1);
        Write16(table, baseOffset + 28, 4);
        Write16(table, baseOffset + 32, 5);
        Write16(table, baseOffset + 34, 0);
        Write16(table, baseOffset + 36, 7);
        return table;
    }

    internal static byte[] SymbolCmap()
    {
        var cmap = Format4();
        Write16(cmap, 6, 0);
        Write16(cmap, 12 + 14, 0xF043);
        Write16(cmap, 12 + 20, 0xF041);
        return cmap;
    }

    private static void Write16(byte[] data, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset), value);

    private static void Write32(byte[] data, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset), value);
}
